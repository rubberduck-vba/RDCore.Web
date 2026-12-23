using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Machines;
using RDCore.Web.Tests.Host;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Machines;

/// <summary>
/// The metrics of a host's machines, and the pool's count and log of the machines it could not make. Each reading is of the meters of the test's own meter
/// factory, so no other test's machines are counted.
/// </summary>
[TestClass]
public sealed class RDWebMetricsTests
{
    private static readonly ProgramInvocation Invocation = new("OrdersController", "GetOrder", ImmutableDictionary<string, JsonNode?>.Empty);

    private static readonly Uri Games = new("file:///c:/app/GamesController.cls");

    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Token => TestContext.CancellationToken;

    // each instrument of the factory's meters as "kind meter/name=value", in the order of the names.
    private static string Read(IMeterFactory meters)
    {
        var read = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, published) =>
        {
            if (ReferenceEquals(instrument.Meter.Scope, meters))
            {
                published.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<int>((instrument, value, _, _) => read.Add(instrument.Name,
            $"{(instrument is ObservableGauge<int> ? "gauge" : instrument is ObservableCounter<int> ? "counter" : "other")} "
            + $"{instrument.Meter.Name}/{instrument.Name}={value}"));
        listener.Start();
        listener.RecordObservableInstruments();
        return string.Join('\n', read.Values);
    }

    private static string Readings(int kept, int abandoned, int failed, int machines)
        => $"gauge RDCore.Web/rdcore.web.kept.machines={kept}\ncounter RDCore.Web/rdcore.web.pool.abandoned={abandoned}\n"
            + $"counter RDCore.Web/rdcore.web.pool.failed={failed}\ngauge RDCore.Web/rdcore.web.pool.machines={machines}";

    private Task<RDWebHostApplication> CreateHostAsync(IComposedProgram program, RecordingLogger logger, params string[] args)
        => RDWebHostApplication.CreateAsync(
            new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production" },
            (_, _, _) => Task.FromResult(program), Token, new InMemoryFileProvider(),
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Logging.ClearProviders();
                builder.Logging.AddProvider(logger);
            });

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task TheHost_ReportsItsPoolsMachinesAndItsKeptMachines_OnAMeterOfItsOwn()
    {
        var program = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()),
            [ControllerDocument.Of(Games, "api/games/{game}", "game",
                new ControllerDocument.Action("NewGame", RDWebAnnotations.HttpPost, "new", NewMachine: true))]);
        await using var host = await CreateHostAsync(program, new RecordingLogger(),
            "--RDWeb:Composition", "app.rdcomposition", "--RDWeb:Pool:MinMachines", "2", "--RDWeb:Pool:MaxMachines", "2");
        await host.Application.StartAsync(Token);
        using var client = host.Application.GetTestClient();

        using var made = await client.PostAsync("api/games/g1/new", null, Token);

        made.EnsureSuccessStatusCode();
        Assert.AreEqual(Readings(kept: 1, abandoned: 0, failed: 0, machines: 2), Read(host.Application.Services.GetRequiredService<IMeterFactory>()));
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task TheHost_LogsAndCountsAMachineItCouldNotMake_ThatNoRequestWaitedFor()
    {
        var makings = 0;
        var program = new ScriptedProgram(
            () => Interlocked.Increment(ref makings) == 1
                ? new ScriptedMachine(_ => ProgramInvocationResult.Ended(ExecutionOutcome.Interrupted, "Interrupted."))
                : throw new InvalidOperationException("no session"),
            [ControllerDocument.Of(Games, "api", null, new ControllerDocument.Action("Hello", RDWebAnnotations.HttpGet, "hello"))]);
        var logger = new RecordingLogger();
        await using var host = await CreateHostAsync(program, logger, "--RDWeb:Composition", "app.rdcomposition", "--RDWeb:Pool:MaxMachines", "1");
        await host.Application.StartAsync(Token);
        using var client = host.Application.GetTestClient();

        using var answer = await client.GetAsync("api/hello", Token);
        Assert.AreSame(logger.Logged, await Task.WhenAny(logger.Logged, Task.Delay(TimeSpan.FromSeconds(30), Token)), "nothing is logged");

        var (category, exception) = logger.Errors.Single();
        Assert.AreEqual(typeof(RDWebMachinePool).FullName, category);
        Assert.AreEqual("no session", exception?.Message);
        Assert.AreEqual(Readings(kept: 0, abandoned: 0, failed: 1, machines: 0), Read(host.Application.Services.GetRequiredService<IMeterFactory>()));
    }

    // two makings that fail and one machine that does not stop, so that the two counters differ; then a reading of a disposed pool and registry.
    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task EachCounter_ReadsItsOwnNumber_AlsoOnceThePoolAndTheKeptMachinesAreDisposed()
    {
        await using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meters = services.GetRequiredService<IMeterFactory>();
        var time = new FakeTimeProvider();
        var stuck = new HeldMachine(stopsWhenCancelled: false);
        var makings = 0;
        var program = new ScriptedProgram(() => Interlocked.Increment(ref makings) switch
        {
            1 or 2 => throw new InvalidOperationException("no session"),
            3 => stuck.Machine,
            _ => new ScriptedMachine(_ => ProgramInvocationResult.Completed()),
        });
        var options = new RDWebMachinePoolOptions { MinMachines = 0, MaxMachines = 1 };
        var pool = await RDWebMachinePool.StartAsync(program, options, Token, time);
        var kept = new RDWebKeptMachines(program, new RDWebKeptMachinesOptions(), time);
        RDWebMetrics.Register(meters, pool, kept);
        var replaced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => pool.InvokeAsync(Invocation, Token));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => pool.InvokeAsync(Invocation, Token));
        var request = pool.InvokeAsync(Invocation, Token);
        await stuck.Entered.Reader.ReadAsync(Token);
        time.Advance(options.RequestTimeout + options.StopTimeout);
        await request.WaitAsync(Token);

        var running = Read(meters);
        await pool.DisposeAsync();
        await kept.DisposeAsync();
        var disposed = Read(meters);
        stuck.Release.SetResult();

        // the abandoned machine's replacement is in the pool, or being made, until the pool is disposed.
        Assert.AreEqual(Readings(kept: 0, abandoned: 1, failed: 2, machines: 1), running);
        StringAssert.Contains(disposed, "rdcore.web.pool.failed=2");
    }

    // the replacement of a machine that went cannot be made: with nobody waiting for it, or with a request that then makes one of its own.
    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AReplacementThatCannotBeMade_IsCountedOnce_AndLoggedOnce(bool aRequestWaits)
    {
        var goes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var makings = 0;
        var program = new ScriptedProgram(() => Interlocked.Increment(ref makings) switch
        {
            1 => new ScriptedMachine(async (_, _) =>
            {
                await goes.Task;
                return ProgramInvocationResult.Ended(ExecutionOutcome.Interrupted, "Interrupted.");
            }),
            2 => throw new InvalidOperationException("no session"),
            _ => new ScriptedMachine(_ => ProgramInvocationResult.Completed()),
        });
        var logger = new RecordingLogger();
        await using var pool = await RDWebMachinePool.StartAsync(program, new RDWebMachinePoolOptions { MaxMachines = 1 }, Token, logger: logger);
        var handled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FailedMakingHandled = () => handled.TrySetResult();
        var first = pool.InvokeAsync(Invocation, Token);
        var waiting = aRequestWaits ? pool.InvokeAsync(Invocation, Token) : null;

        goes.SetResult();
        await handled.Task.WaitAsync(Token);
        await first.WaitAsync(Token);
        if (waiting is not null)
        {
            Assert.AreEqual(ExecutionOutcome.Completed, (await waiting.WaitAsync(Token)).Outcome);
        }

        Assert.AreEqual(1, pool.Failed);
        Assert.AreEqual("no session", logger.Errors.Single().Exception?.Message);
    }

    // a request's own making fails: the request gets the error when the pool holds no machine, and waits again for the other one when it does.
    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AMachineARequestCannotMake_IsCountedOnce_AndLoggedOnlyWhenTheRequestDoesNotGetIt(bool anotherMachineRuns)
    {
        var held = new HeldMachine();
        var makings = 0;
        var program = new ScriptedProgram(() => Interlocked.Increment(ref makings) == 1 && anotherMachineRuns
            ? held.Machine
            : throw new InvalidOperationException("no session"));
        var logger = new RecordingLogger();
        await using var pool = await RDWebMachinePool.StartAsync(program,
            new RDWebMachinePoolOptions { MinMachines = anotherMachineRuns ? 1 : 0, MaxMachines = 2 }, Token, logger: logger);
        var handled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FailedMakingHandled = () => handled.TrySetResult();

        if (anotherMachineRuns)
        {
            var first = pool.InvokeAsync(Invocation, Token);
            await held.Entered.Reader.ReadAsync(Token);
            var second = pool.InvokeAsync(Invocation, Token);
            await handled.Task.WaitAsync(Token);
            held.Release.SetResult();
            await first.WaitAsync(Token);
            Assert.AreEqual(ExecutionOutcome.Completed, (await second.WaitAsync(Token)).Outcome, "the request is served");
            Assert.AreEqual("no session", logger.Errors.Single().Exception?.Message);
        }
        else
        {
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => pool.InvokeAsync(Invocation, Token));
            Assert.IsEmpty(logger.Errors, "the request has the error");
        }

        Assert.AreEqual(1, pool.Failed);
    }

    // the making ends because its request does: aborted, or past its deadline.
    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(true)]
    [DataRow(false)]
    public async Task AMakingCancelledWithItsRequest_IsNotCounted(bool aborted)
    {
        var time = new FakeTimeProvider();
        var making = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var program = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()))
        {
            Making = token =>
            {
                making.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, token);
            },
        };
        var options = new RDWebMachinePoolOptions { MinMachines = 0, MaxMachines = 1 };
        await using var pool = await RDWebMachinePool.StartAsync(program, options, Token, time);
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var request = pool.InvokeAsync(Invocation, abort.Token);
        await making.Task.WaitAsync(Token);

        if (aborted)
        {
            await abort.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => request.WaitAsync(Token));
        }
        else
        {
            time.Advance(options.RequestTimeout);
            Assert.AreEqual(ExecutionOutcome.Refused, (await request.WaitAsync(Token)).Outcome);
        }

        Assert.AreEqual(0, pool.Failed);
    }

    // the pool's errors, logged to it or to a logger of the pool's category, each with that category; Logged completes at the first. ASP.NET Core's own
    // are not kept.
    private sealed class RecordingLogger : ILoggerProvider, ILogger
    {
        private readonly TaskCompletionSource _logged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly string _category;

        public RecordingLogger()
        {
            _category = string.Empty;
            Errors = new();
        }

        private RecordingLogger(RecordingLogger provider, string category)
        {
            _category = category;
            _logged = provider._logged;
            Errors = provider.Errors;
        }

        public ConcurrentQueue<(string Category, Exception? Exception)> Errors { get; }

        public Task Logged => _logged.Task;

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error && (_category.Length == 0 || _category == typeof(RDWebMachinePool).FullName))
            {
                Errors.Enqueue((_category, exception));
                _logged.TrySetResult();
            }
        }

        public void Dispose()
        {
        }
    }
}
