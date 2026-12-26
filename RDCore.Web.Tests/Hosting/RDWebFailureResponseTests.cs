using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RDCore.Runtime.Hosting;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using RDCore.Web.Machines;
using RDCore.Web.Tests.Host;
using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Hosting;

/// <summary>
/// What a <c>500</c> of RDWeb's own tells the visitor and the log. An error's description can hold the program's data, so it reaches a visitor in the
/// Development environment only, and no log line. The application is served in memory (TestServer). The machine's answers are the test's, except where the
/// host serves a composed program.
/// </summary>
[TestClass]
public sealed class RDWebFailureResponseTests
{
    private const string Category = "RDCore.Web.Requests";

    // in everything a program's error, or a visitor's request, can hold.
    private const string Mark = "7f3a-mark";

    // what rdc compose wrote from Samples/RDWebHosted: Fixtures/Compose-Fixtures.ps1 rewrites it.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebHosted.rdcomposition");

    private static readonly RDWebEndpoint Endpoint
        = RDWebEndpoint.FromAnnotation("SecretController", "api/secrets", "LookUp", ["id"], RDWebAnnotations.HttpGet, "{id}")!;

    public TestContext TestContext { get; set; } = null!;

    private static ProgramInvocationResult RunTimeError()
        => ProgramInvocationResult.RuntimeError(31999, $"description {Mark}", $"code-{Mark}") with { ErrorVerbose = $"verbose {Mark}" };

    [TestMethod]
    [DataRow("Production")]
    [DataRow("Staging")]
    public async Task OutsideDevelopment_ARunTimeError_AnswersAPlainInternalServerError(string environment)
    {
        await using var app = await Served.StartAsync(environment, _ => RunTimeError(), TestContext.CancellationToken);

        using var response = await app.Client.GetAsync($"api/secrets/{Mark}", TestContext.CancellationToken);

        var headers = string.Join('\n', response.Headers.Concat(response.Content.Headers).Select(header => $"{header.Key}: {string.Join(',', header.Value)}"));
        Assert.DoesNotContain(Mark, headers);
        AssertPlain(response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    // the visitor's mistake, not a failure of the site: the answer is the same in every environment, and nothing is logged.
    [TestMethod]
    [DataRow("Production")]
    [DataRow("Development")]
    public async Task ARefusedArgument_AnswersBadRequest_NamingItsParameter_AndNothingElseOfTheError(string environment)
    {
        await using var app = await Served.StartAsync(environment, _ => RunTimeError() with { RefusedArgument = "id" }, TestContext.CancellationToken);

        using var response = await app.Client.GetAsync($"api/secrets/{Mark}", TestContext.CancellationToken);

        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, body);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonNode.Parse(body)!.AsObject();
        Assert.Contains("'id'", (string?)problem["detail"] ?? string.Empty, body);
        Assert.IsNull(problem["errorNumber"], body);
        Assert.IsNull(problem["errorCode"], body);
        Assert.DoesNotContain(Mark, body);
        Assert.IsEmpty(app.Log.OfRDWeb);
    }

    [TestMethod]
    [DataRow("Production")]
    [DataRow("Development")]
    public async Task ARunTimeError_IsLoggedOnce_WithItsNumberAndPlace_AndNothingElseOfIt(string environment)
    {
        await using var app = await Served.StartAsync(environment, _ => RunTimeError(), TestContext.CancellationToken);

        using var response = await app.Client.GetAsync($"api/secrets/{Mark}?query={Mark}", TestContext.CancellationToken);

        var line = Assert.ContainsSingle(app.Log.OfRDWeb);
        Assert.AreEqual(LogLevel.Error, line.Level);
        Assert.AreEqual("SecretController", line.Values["Module"]);
        Assert.AreEqual("LookUp", line.Values["Procedure"]);
        Assert.AreEqual(ExecutionOutcome.RuntimeError, line.Values["Outcome"]);
        Assert.AreEqual(31999, line.Values["Number"]);
        Assert.IsNull(line.Exception);
        Assert.DoesNotContain(Mark, line.Message);
        Assert.DoesNotContain("api/secrets", line.Message);
        CollectionAssert.AreEquivalent(new[] { "Module", "Procedure", "Outcome", "Number", "{OriginalFormat}" }, line.Values.Keys.ToArray());
    }

    [TestMethod]
    [DataRow(ExecutionOutcome.NotFound)]
    [DataRow(ExecutionOutcome.Halted)]
    [DataRow(ExecutionOutcome.NotImplemented)]
    [DataRow(ExecutionOutcome.Interrupted)]
    public async Task OutsideDevelopment_ARunThatDoesNotComplete_AnswersAPlainInternalServerError_AndIsLogged(ExecutionOutcome outcome)
    {
        await using var app = await Served.StartAsync("Production", _ => ProgramInvocationResult.Ended(outcome, $"why {Mark}"),
            TestContext.CancellationToken);

        using var response = await app.Client.GetAsync("api/secrets/1", TestContext.CancellationToken);

        AssertPlain(response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
        var line = Assert.ContainsSingle(app.Log.OfRDWeb);
        Assert.AreEqual(outcome, line.Values["Outcome"]);
        Assert.DoesNotContain(Mark, line.Message);
    }

    [TestMethod]
    public async Task OutsideDevelopment_AResponseThatCannotBeRead_AnswersAPlainInternalServerError_AndIsLogged()
    {
        await using var app = await Served.StartAsync("Production", _ => RunTimeError(), TestContext.CancellationToken);
        var context = app.Context(TestContext.CancellationToken);

        await RDWebRequests.AnswerOf(context, Endpoint, ProgramInvocationResult.Returned(JsonValue.Create(Mark))).ExecuteAsync(context);

        AssertPlain((HttpStatusCode)context.Response.StatusCode, BodyOf(context));
        var line = Assert.ContainsSingle(app.Log.OfRDWeb);
        Assert.DoesNotContain(Mark, line.Message);
    }

    // the program wrote these: a status its action or its OnError chose, with its detail.
    [TestMethod]
    [DataRow(500)]
    [DataRow(422)]
    public async Task OutsideDevelopment_AStatusTheProgramChose_AnswersWithItsDetail_AndIsNotLogged(int status)
    {
        await using var app = await Served.StartAsync("Production", _ => RunTimeError(), TestContext.CancellationToken);
        var context = app.Context(TestContext.CancellationToken);
        var chosen = new JsonObject { ["IsResult"] = true, ["StatusCode"] = status, ["Detail"] = "the program's own words" };

        await RDWebRequests.AnswerOf(context, Endpoint, ProgramInvocationResult.Returned(chosen)).ExecuteAsync(context);

        Assert.AreEqual(status, context.Response.StatusCode);
        Assert.AreEqual("the program's own words", (string?)JsonNode.Parse(BodyOf(context))!["detail"]);
        Assert.IsEmpty(app.Log.OfRDWeb);
    }

    [TestMethod]
    public async Task OutsideDevelopment_ARefusedRequest_SaysWhy_AndIsNotLogged()
    {
        await using var app = await Served.StartAsync("Production",
            _ => ProgramInvocationResult.Ended(ExecutionOutcome.Refused, "A program is running."), TestContext.CancellationToken);

        using var response = await app.Client.GetAsync("api/secrets/1", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.CancellationToken))!;
        Assert.AreEqual("A program is running.", (string?)problem["detail"]);
        Assert.IsEmpty(app.Log.OfRDWeb);
    }

    // a run-time error raised for a visitor who has left is still an error of the site.
    [TestMethod]
    [DataRow(ExecutionOutcome.Interrupted, 0)]
    [DataRow(ExecutionOutcome.RuntimeError, 1)]
    public async Task ARunOfAVisitorWhoLeft_IsLogged_UnlessTheirLeavingInterruptedIt(ExecutionOutcome outcome, int logged)
    {
        using var visitor = new CancellationTokenSource();
        await using var app = await Served.StartAsync("Production", _ =>
        {
            visitor.Cancel();
            return outcome is ExecutionOutcome.RuntimeError ? RunTimeError() : ProgramInvocationResult.Ended(outcome, "interrupted");
        }, TestContext.CancellationToken);
        var context = app.Context(visitor.Token);

        await RDWebRequests.ServeAsync(context, Endpoint, app.Pool, keptMachines: null);

        Assert.AreEqual(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.HasCount(logged, app.Log.OfRDWeb);
    }

    // a composed program's own unhandled error, served by the host, with every line of every category kept. The Development row says what the description
    // is, so that the other row looks for the right words.
    [TestMethod]
    [TestCategory("Slow")]
    [DataRow("Production")]
    [DataRow("Development")]
    public async Task ARealProgramsUnhandledError_IsDescribedInDevelopmentOnly_AndByNoLogLine(string environment)
    {
        const string description = "Division by zero";
        var log = new Recorder();
        await using var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", Composition], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = environment,
            },
            ComposedProgramFile.LoadAsync, TestContext.CancellationToken, new InMemoryFileProvider(), builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Logging.ClearProviders();
                builder.Logging.AddProvider(log);
                builder.Logging.AddFilter<Recorder>(null, LogLevel.Trace);
            });
        await host.Application.StartAsync(TestContext.CancellationToken);
        using var client = host.Application.GetTestClient();

        using var response = await client.GetAsync("api/orders/ratio/0", TestContext.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);

        if (environment == "Development")
        {
            Assert.AreEqual(description, (string?)JsonNode.Parse(body)!["detail"], body);
        }
        else
        {
            AssertPlain(response.StatusCode, body);
        }

        Assert.AreEqual(11, Assert.ContainsSingle(log.OfRDWeb).Values["Number"]);
        Assert.IsEmpty(log.All.Where(line => $"{line.Message} {string.Join(' ', line.Values.Values)} {line.Exception}"
            .Contains(description, StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow("Production")]
    [DataRow("Staging")]
    public async Task OutsideDevelopment_AnException_AnswersAPlainInternalServerError(string environment)
    {
        await using var app = await Served.StartAsync(environment, BreaksWithTheMark, TestContext.CancellationToken);

        using var response = await app.Client.GetAsync("api/secrets/1", TestContext.CancellationToken);

        var headers = string.Join('\n', response.Headers.Concat(response.Content.Headers).Select(header => $"{header.Key}: {string.Join(',', header.Value)}"));
        Assert.DoesNotContain(Mark, headers);
        AssertPlain(response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    [TestMethod]
    public async Task AnException_IsLoggedOnce_WithItsPlaceTypesAndStack_AndNoMessageByAnyLine()
    {
        await using var app = await Served.StartAsync("Production", BreaksWithTheMark, TestContext.CancellationToken);

        using var response = await app.Client.GetAsync("api/secrets/1", TestContext.CancellationToken);

        var line = Assert.ContainsSingle(app.Log.OfRDWeb);
        Assert.AreEqual(LogLevel.Error, line.Level);
        Assert.AreEqual("SecretController", line.Values["Module"]);
        Assert.AreEqual("LookUp", line.Values["Procedure"]);
        Assert.AreEqual(typeof(InvalidOperationException).FullName, line.Values["Exception"]);
        var stack = (string)line.Values["Stack"]!;
        Assert.Contains(nameof(BreaksWithTheMark), stack);
        Assert.Contains(typeof(KeyNotFoundException).FullName!, stack);
        Assert.Contains(typeof(FormatException).FullName!, stack);
        Assert.Contains(nameof(BreaksInside), stack);
        CollectionAssert.AreEquivalent(new[] { "Module", "Procedure", "Exception", "Stack", "{OriginalFormat}" }, line.Values.Keys.ToArray());
        Assert.IsNull(line.Exception);
        Assert.IsEmpty(app.Log.All.Where(each => $"{each.Message} {string.Join(' ', each.Values.Values)} {each.Exception}"
            .Contains(Mark, StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task AnAggregateException_IsLoggedWithTheTypeOfEachExceptionInIt_AndNoMessage()
    {
        await using var app = await Served.StartAsync("Production",
            _ => throw new AggregateException(Mark, new KeyNotFoundException(Mark), new FormatException(Mark)), TestContext.CancellationToken);

        using var response = await app.Client.GetAsync("api/secrets/1", TestContext.CancellationToken);

        var line = Assert.ContainsSingle(app.Log.OfRDWeb);
        Assert.AreEqual(typeof(AggregateException).FullName, line.Values["Exception"]);
        var stack = (string)line.Values["Stack"]!;
        Assert.Contains(typeof(KeyNotFoundException).FullName!, stack);
        Assert.Contains(typeof(FormatException).FullName!, stack);
        Assert.DoesNotContain(Mark, line.Message);
    }

    // the response fails as it is written, before it starts: what the answer had set goes with it.
    [TestMethod]
    public async Task OutsideDevelopment_AResponseThatThrowsAsItIsWritten_AnswersAPlainInternalServerError_AndIsLogged()
    {
        await using var app = await Served.StartAsync("Production", _ => ProgramInvocationResult.Returned(JsonValue.Create("value")),
            TestContext.CancellationToken);
        var context = app.Context(TestContext.CancellationToken);
        context.Features.Set<IHttpResponseBodyFeature>(new FailsToStartOnce(context.Features.GetRequiredFeature<IHttpResponseBodyFeature>(),
            new InvalidOperationException(Mark)));

        await RDWebRequests.ServeAsync(context, Endpoint, app.Pool, keptMachines: null);

        AssertPlain((HttpStatusCode)context.Response.StatusCode, BodyOf(context));
        Assert.IsNull(context.Response.ContentLength, "the length of the value's body is not the problem's");
        var line = Assert.ContainsSingle(app.Log.OfRDWeb);
        Assert.AreEqual(typeof(InvalidOperationException).FullName, line.Values["Exception"]);
        Assert.DoesNotContain(Mark, line.Message);
    }

    // in Development ASP.NET Core shows an exception whole, and a request it refuses has the status it gives.
    [TestMethod]
    [DataRow("Development", false)]
    [DataRow("Production", true)]
    public async Task AnExceptionOfAspNetCores_GoesOn_AndIsNotLogged(string environment, bool refusedRequest)
    {
        Exception thrown = refusedRequest
            ? new BadHttpRequestException(Mark, StatusCodes.Status413PayloadTooLarge)
            : new InvalidOperationException(Mark);
        await using var app = await Served.StartAsync(environment, _ => throw thrown, TestContext.CancellationToken);

        var escaped = await EscapedAsync(app, app.Context(TestContext.CancellationToken));

        Assert.AreSame(thrown, escaped);
        Assert.IsEmpty(app.Log.OfRDWeb);
    }

    // what a visitor's leaving causes goes on to ASP.NET Core; anything else is an error of the site.
    [TestMethod]
    [DataRow(typeof(OperationCanceledException), true, true)]
    [DataRow(typeof(IOException), true, true)]
    [DataRow(typeof(OperationCanceledException), false, false)]
    [DataRow(typeof(IOException), false, false)]
    [DataRow(typeof(InvalidOperationException), true, false)]
    public async Task AnExceptionOfAVisitorWhoLeft_IsRDWebs_UnlessTheirLeavingCausesIt(Type type, bool left, bool goesOn)
    {
        var thrown = (Exception)Activator.CreateInstance(type, Mark)!;
        using var visitor = new CancellationTokenSource();
        await using var app = await Served.StartAsync("Production", _ =>
        {
            if (left)
            {
                visitor.Cancel();
            }

            throw thrown;
        }, TestContext.CancellationToken);
        var context = app.Context(visitor.Token);

        var escaped = await EscapedAsync(app, context);

        Assert.AreSame(goesOn ? thrown : null, escaped);
        Assert.HasCount(goesOn ? 0 : 1, app.Log.OfRDWeb);
        if (!goesOn)
        {
            Assert.AreEqual(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        }
    }

    private static async Task<Exception?> EscapedAsync(Served app, HttpContext context)
    {
        try
        {
            await RDWebRequests.ServeAsync(context, Endpoint, app.Pool, keptMachines: null);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    // a machine that fails with an exception inside an exception inside another, each with the mark.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ProgramInvocationResult BreaksWithTheMark(ProgramInvocation invocation)
    {
        try
        {
            return BreaksInside();
        }
        catch (Exception inner)
        {
            throw new InvalidOperationException($"outer {Mark}", inner) { Data = { ["key"] = Mark } };
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ProgramInvocationResult BreaksInside()
        => throw new KeyNotFoundException($"inner {Mark}", new FormatException($"innermost {Mark}"));

    // ASP.NET Core's own members of a 500, and no other: no detail, number, code or name.
    private static void AssertPlain(HttpStatusCode status, string body)
    {
        Assert.AreEqual(HttpStatusCode.InternalServerError, status, body);
        var problem = JsonNode.Parse(body)!.AsObject();
        CollectionAssert.AreEquivalent(new[] { "type", "title", "status" }, problem.Select(member => member.Key).ToArray(), body);
        Assert.DoesNotContain(Mark, body);
        Assert.DoesNotContain("31999", body);
        Assert.DoesNotContain("SecretController", body);
        Assert.DoesNotContain("LookUp", body);
    }

    private static string BodyOf(HttpContext context) => Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());

    // the endpoint served in memory, on a pool of one machine, with what is logged kept.
    private sealed class Served : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private Served(WebApplication app, RDWebMachinePool pool, Recorder log)
        {
            _app = app;
            Pool = pool;
            Log = log;
            Client = app.GetTestClient();
        }

        public RDWebMachinePool Pool { get; }

        public Recorder Log { get; }

        public HttpClient Client { get; }

        public static async Task<Served> StartAsync(string environment, Func<ProgramInvocation, ProgramInvocationResult> answer, CancellationToken token)
        {
            var pool = await RDWebMachinePool.StartAsync(new ScriptedProgram(() => new ScriptedMachine(answer)),
                new() { MinMachines = 1, MaxMachines = 1 }, token);
            var log = new Recorder();
            // an empty builder reads no appsettings.json and no environment variable.
            var builder = WebApplication.CreateEmptyBuilder(new() { EnvironmentName = environment });
            builder.WebHost.UseTestServer();
            builder.Services.AddRouting();
            builder.Logging.AddProvider(log);
            builder.Logging.SetMinimumLevel(LogLevel.Trace);
            var app = builder.Build();
            app.UseRouting();
            app.MapRDWebEndpoints([Endpoint], pool);
            await app.StartAsync(token);
            return new Served(app, pool, log);
        }

        // a request of the application that a test gives to RDWeb itself.
        public DefaultHttpContext Context(CancellationToken aborted)
        {
            var context = new DefaultHttpContext { RequestServices = _app.Services, RequestAborted = aborted };
            context.Response.Body = new MemoryStream();
            return context;
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
            await Pool.DisposeAsync();
        }
    }

    // a response body whose first start fails, and every later one is the inner one's.
    private sealed class FailsToStartOnce(IHttpResponseBodyFeature inner, Exception failure) : IHttpResponseBodyFeature
    {
        private bool _failed;

        public Stream Stream => inner.Stream;

        public PipeWriter Writer => inner.Writer;

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            if (_failed)
            {
                return inner.StartAsync(cancellationToken);
            }

            _failed = true;
            throw failure;
        }

        public Task CompleteAsync() => inner.CompleteAsync();

        public void DisableBuffering() => inner.DisableBuffering();

        public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default)
            => inner.SendFileAsync(path, offset, count, cancellationToken);
    }

    internal sealed record class Line(string Category, LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Values, Exception? Exception);

    // every line logged, from any thread.
    internal sealed class Recorder : ILoggerProvider
    {
        private readonly ConcurrentQueue<Line> _lines = new();

        public Line[] All => [.. _lines];

        public Line[] OfRDWeb => [.. _lines.Where(line => line.Category == Category)];

        public ILogger CreateLogger(string categoryName) => new Named(categoryName, _lines);

        public void Dispose()
        {
        }

        private sealed class Named(string category, ConcurrentQueue<Line> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
                => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                // a line of the framework's may name one value twice.
                var values = new Dictionary<string, object?>();
                foreach (var (name, value) in state as IEnumerable<KeyValuePair<string, object?>> ?? [])
                {
                    values[name] = value;
                }

                lines.Enqueue(new Line(category, logLevel, formatter(state, exception), values, exception));
            }
        }
    }
}
