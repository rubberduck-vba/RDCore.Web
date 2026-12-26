using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Machines;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Machines;

/// <summary>
/// The machines kept between requests, each for a key (<see cref="RDWebKeptMachines"/>): no reset, one request per machine at a time, the outcomes that end
/// a machine, the idle deadline, the request deadlines and the limit. What runs at once is set by the test (each held machine keeps its invocation until the
/// test releases it), and every deadline runs on a fake clock that only the test moves, so no outcome depends on timing.
/// </summary>
[TestClass]
public sealed class RDWebKeptMachinesTests
{
    private const string Game = "game-1";

    private static readonly ProgramInvocation Invocation = new("GamesController", "Attack", ImmutableDictionary<string, JsonNode?>.Empty);

    private static readonly RDWebKeptMachinesOptions Options = new();

    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Token => TestContext.CancellationToken;

    private static ScriptedMachine Answering(ProgramInvocationResult result) => new(_ => result);

    private static ScriptedProgram Completing() => new(() => Answering(ProgramInvocationResult.Completed()));

    // a request to the registry, which the test's own hang guard (its token) ends if a broken registry never answers it.
    private Task<RDWebKeptMachineAnswer> InvokeAsync(RDWebKeptMachines kept, string key = Game, bool makesMachine = false)
        => kept.InvokeAsync(key, Invocation, makesMachine, Token).WaitAsync(Token);

    private Task<RDWebKeptMachineAnswer> MakeAsync(RDWebKeptMachines kept, string key = Game) => InvokeAsync(kept, key, makesMachine: true);

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestThatMakesAMachine_RunsOnIt_AndEveryLaterRequestOfItsKeyRunsOnTheSameMachine_NeverReset()
    {
        var maker = Completing();
        await using var kept = new RDWebKeptMachines(maker, Options);

        var made = await MakeAsync(kept);
        var later = await InvokeAsync(kept);
        await InvokeAsync(kept);

        Assert.AreEqual(RDWebKeptMachineStatus.Served, made.Status);
        Assert.AreEqual(ExecutionOutcome.Completed, later.Result?.Outcome);
        Assert.HasCount(1, maker.Made);
        Assert.HasCount(3, maker[0].Invocations);
        Assert.AreEqual(0, maker[0].Resets);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task TwoKeys_EachHaveAMachineOfTheirOwn()
    {
        var maker = Completing();
        await using var kept = new RDWebKeptMachines(maker, Options);

        await MakeAsync(kept, "game-1");
        await MakeAsync(kept, "game-2");
        await InvokeAsync(kept, "game-2");

        Assert.AreEqual(2, kept.Count);
        Assert.HasCount(1, maker[0].Invocations);
        Assert.HasCount(2, maker[1].Invocations);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestForAKeyWithNoMachine_ReachesNone()
    {
        var maker = Completing();
        await using var kept = new RDWebKeptMachines(maker, Options);

        var answer = await InvokeAsync(kept);

        Assert.AreEqual(RDWebKeptMachineStatus.NoMachine, answer.Status);
        Assert.IsNull(answer.Result);
        Assert.IsEmpty(maker.Made);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestThatMakesAMachineForAKeyThatHasOne_IsNotRun()
    {
        var maker = Completing();
        await using var kept = new RDWebKeptMachines(maker, Options);
        await MakeAsync(kept);

        var answer = await MakeAsync(kept);

        Assert.AreEqual(RDWebKeptMachineStatus.AlreadyMade, answer.Status);
        Assert.HasCount(1, maker.Made);
        Assert.HasCount(1, maker[0].Invocations);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestThatWouldMakeOneMachineMoreThanTheMaximum_IsRefused_AndTheKeptMachinesStay()
    {
        var maker = Completing();
        await using var kept = new RDWebKeptMachines(maker, Options with { MaxMachines = 2 });
        await MakeAsync(kept, "game-1");
        await MakeAsync(kept, "game-2");

        var answer = await MakeAsync(kept, "game-3");

        Assert.AreEqual(RDWebKeptMachineStatus.Full, answer.Status);
        Assert.HasCount(2, maker.Made);
        Assert.AreEqual(RDWebKeptMachineStatus.Served, (await InvokeAsync(kept, "game-1")).Status);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task TwoRequestsOfOneKey_RunOneAtATime_InTheOrderTheyArrive()
    {
        var held = new HeldMachine();
        await using var kept = new RDWebKeptMachines(new ScriptedProgram(() => held.Machine), Options);

        var first = MakeAsync(kept);
        await held.Entered.Reader.ReadAsync(Token);
        var second = InvokeAsync(kept);

        Assert.HasCount(1, held.Machine.Invocations, "the second request waits for the machine");
        held.Release.SetResult();
        await Task.WhenAll(first, second);

        Assert.HasCount(2, held.Machine.Invocations);
        Assert.AreEqual(1, held.MostAtOnce);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestOfAKeyWhoseMachineIsBeingMade_WaitsForIt_AndRunsOnIt()
    {
        var making = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var machine = Answering(ProgramInvocationResult.Completed());
        await using var kept = new RDWebKeptMachines(new ScriptedProgram(() => machine) { Making = making.Task.WaitAsync }, Options);

        var first = MakeAsync(kept);
        var second = InvokeAsync(kept);
        Assert.IsFalse(second.IsCompleted, "the machine of its key is being made");
        making.SetResult();
        await Task.WhenAll(first, second);

        Assert.AreEqual(RDWebKeptMachineStatus.Served, (await second).Status);
        Assert.HasCount(2, machine.Invocations);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(ExecutionOutcome.Completed)]
    [DataRow(ExecutionOutcome.RuntimeError)]
    [DataRow(ExecutionOutcome.NotFound)]
    public async Task AMachineWhoseRequestEndedAsARunEnds_IsKept(ExecutionOutcome outcome)
    {
        var maker = new ScriptedProgram(() => Answering(ResultOf(outcome)));
        await using var kept = new RDWebKeptMachines(maker, Options);

        await MakeAsync(kept);
        var answer = await InvokeAsync(kept);

        Assert.AreEqual(outcome, answer.Result?.Outcome);
        Assert.HasCount(2, maker[0].Invocations);
        Assert.IsFalse(maker[0].IsDisposed);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineWhoseProgramAnErrorEnded_IsDisposed_AndItsKeyCanMakeAnother()
    {
        var ended = ProgramInvocationResult.RuntimeError(5, "Invalid procedure call or argument", "VBR00005") with { EndedProgram = true };
        var made = 0;
        var maker = new ScriptedProgram(() => Answering(Interlocked.Increment(ref made) == 1 ? ended : ProgramInvocationResult.Completed()));
        await using var kept = new RDWebKeptMachines(maker, Options);

        var answer = await MakeAsync(kept);
        var next = await InvokeAsync(kept);

        Assert.AreSame(ended, answer.Result, "the request is answered with the error");
        Assert.AreEqual(RDWebKeptMachineStatus.NoMachine, next.Status);
        await maker[0].AssertDisposedAsync("a machine whose program ended is disposed", Token);
        Assert.AreEqual(RDWebKeptMachineStatus.Served, (await MakeAsync(kept)).Status);
        Assert.HasCount(2, maker.Made);
    }

    // a refused argument, as a runtime answers one: the procedure did not run, and the program goes on.
    private static readonly ProgramInvocationResult Refused = ProgramInvocationResult.RuntimeError(13, "Type mismatch", "VBR00013")
        with { RefusedArgument = "id", EndedProgram = false };

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AnArgumentRefusedToTheRequestThatMakesAMachine_LeavesNoMachine_AndItsKeyCanMakeAnother()
    {
        var made = 0;
        var maker = new ScriptedProgram(() => Answering(Interlocked.Increment(ref made) == 1 ? Refused : ProgramInvocationResult.Completed()));
        await using var kept = new RDWebKeptMachines(maker, Options);

        var answer = await MakeAsync(kept);
        var next = await InvokeAsync(kept);

        Assert.AreSame(Refused, answer.Result, "the request is answered with the refusal");
        Assert.AreEqual(RDWebKeptMachineStatus.NoMachine, next.Status);
        await maker[0].AssertDisposedAsync("the machine the refused request made is disposed", Token);
        Assert.AreEqual(RDWebKeptMachineStatus.Served, (await MakeAsync(kept)).Status);
        Assert.HasCount(2, maker.Made);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AnArgumentRefusedOnAMachineMadeBefore_KeepsTheMachine()
    {
        var requests = 0;
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ++requests == 2 ? Refused : ProgramInvocationResult.Completed()));
        await using var kept = new RDWebKeptMachines(maker, Options);
        await MakeAsync(kept);

        var answer = await InvokeAsync(kept);
        var next = await InvokeAsync(kept);

        Assert.AreSame(Refused, answer.Result);
        Assert.AreEqual(RDWebKeptMachineStatus.Served, next.Status);
        Assert.HasCount(3, maker[0].Invocations);
        Assert.IsFalse(maker[0].IsDisposed);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(null, 1)]
    [DataRow(false, 0)]
    public async Task AMachineThatDoesNotSayWhetherItsProgramEnded_IsKept_AndTheLogSaysSoOnce(bool? ended, int warnings)
    {
        var maker = new ScriptedProgram(() => Answering(ProgramInvocationResult.RuntimeError(13, "Type mismatch", "VBR00013") with { EndedProgram = ended }));
        var log = new WarningLog();
        await using var kept = new RDWebKeptMachines(maker, Options, logger: log);

        await MakeAsync(kept);
        await InvokeAsync(kept);

        Assert.HasCount(2, maker[0].Invocations);
        Assert.IsFalse(maker[0].IsDisposed);
        Assert.HasCount(warnings, log.Warnings);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(ExecutionOutcome.Halted)]
    [DataRow(ExecutionOutcome.Interrupted)]
    [DataRow(ExecutionOutcome.Suspended)]
    [DataRow(ExecutionOutcome.Refused)]
    public async Task AMachineWhoseRequestEndedAnyOtherWay_IsDisposed_AndItsKeyHasNoMachine(ExecutionOutcome outcome)
    {
        var maker = new ScriptedProgram(() => Answering(ResultOf(outcome)));
        await using var kept = new RDWebKeptMachines(maker, Options);

        var answer = await MakeAsync(kept);

        Assert.AreEqual(outcome, answer.Result?.Outcome, "the request is answered as its machine answered it");
        Assert.AreEqual(RDWebKeptMachineStatus.NoMachine, (await InvokeAsync(kept)).Status);
        Assert.AreEqual(0, kept.Count);
        await maker[0].AssertDisposedAsync("a machine whose request ended so is disposed", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestThatWaitsForAMachineThatThenEnds_ReachesNone()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // the request that makes the machine ends it, with an End statement, once the test releases it.
        var machine = new ScriptedMachine(async (_, _) =>
        {
            entered.TrySetResult();
            await release.Task;
            return ProgramInvocationResult.Ended(ExecutionOutcome.Halted, "End.");
        });
        await using var kept = new RDWebKeptMachines(new ScriptedProgram(() => machine), Options);
        var first = MakeAsync(kept);
        await entered.Task.WaitAsync(Token);

        var waiting = InvokeAsync(kept);
        release.SetResult();
        await first;

        Assert.AreEqual(RDWebKeptMachineStatus.NoMachine, (await waiting).Status);
        Assert.HasCount(1, machine.Invocations);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineWhoseInvocationThrows_IsDisposed_AndItsKeyHasNoMachine()
    {
        var calls = 0;
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ =>
            Interlocked.Increment(ref calls) == 2 ? throw new InvalidOperationException("the session failed") : ProgramInvocationResult.Completed()));
        await using var kept = new RDWebKeptMachines(maker, Options);
        await MakeAsync(kept);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => InvokeAsync(kept));

        Assert.AreEqual(RDWebKeptMachineStatus.NoMachine, (await InvokeAsync(kept)).Status);
        await maker[0].AssertDisposedAsync("a machine whose invocation threw is disposed", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineThatCannotBeMade_LeavesItsKeyFree()
    {
        var makes = 0;
        var maker = new ScriptedProgram(() =>
            Interlocked.Increment(ref makes) == 1 ? throw new InvalidOperationException("no session") : Answering(ProgramInvocationResult.Completed()));
        await using var kept = new RDWebKeptMachines(maker, Options);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => MakeAsync(kept));

        Assert.AreEqual(0, kept.Count);
        Assert.AreEqual(RDWebKeptMachineStatus.Served, (await MakeAsync(kept)).Status);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineWithNoRequestForItsIdleTimeout_IsDisposed_AndEachRequestRestartsTheTimeout()
    {
        var time = new FakeTimeProvider();
        var maker = Completing();
        await using var kept = new RDWebKeptMachines(maker, Options, time);
        var almost = Options.IdleTimeout - TimeSpan.FromSeconds(1);
        await MakeAsync(kept);

        time.Advance(almost);
        await InvokeAsync(kept);
        time.Advance(almost);
        Assert.IsFalse(maker[0].IsDisposed, "the second request restarted the idle timeout");

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.AreEqual(RDWebKeptMachineStatus.NoMachine, (await InvokeAsync(kept)).Status);
        await maker[0].AssertDisposedAsync("a machine idle past its timeout is disposed", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AnIdleTimeoutThatPassedBeforeARequest_DoesNotEndTheMachine_WhenItIsHandledAfterIt()
    {
        var time = new LateTimeProvider();
        await using var kept = new RDWebKeptMachines(Completing(), Options, time);
        await MakeAsync(kept);

        time.Late = true;
        time.Advance(Options.IdleTimeout);
        Assert.AreEqual(RDWebKeptMachineStatus.Served, (await InvokeAsync(kept)).Status);
        Assert.AreEqual(1, time.RunLate(), "the idle timeout passed, and nothing had handled it");

        Assert.AreEqual(RDWebKeptMachineStatus.Served, (await InvokeAsync(kept)).Status, "the request restarted the idle timeout");
        time.Advance(Options.IdleTimeout);
        Assert.AreEqual(RDWebKeptMachineStatus.NoMachine, (await InvokeAsync(kept)).Status);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineServingARequest_IsNotIdle()
    {
        var time = new FakeTimeProvider();
        var options = Options with { IdleTimeout = TimeSpan.FromSeconds(10), RequestTimeout = TimeSpan.FromMinutes(1) };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;

        // the request that makes the machine ends at once; the next one holds the machine until the test releases it.
        var machine = new ScriptedMachine(async (_, _) =>
        {
            if (Interlocked.Increment(ref calls) == 2)
            {
                entered.SetResult();
                await release.Task;
            }

            return ProgramInvocationResult.Completed();
        });
        await using var kept = new RDWebKeptMachines(new ScriptedProgram(() => machine), options, time);
        await MakeAsync(kept);
        Assert.AreEqual(1, kept.Count, "the machine is kept, for the request that holds it");

        var request = InvokeAsync(kept);
        await entered.Task.WaitAsync(Token);
        time.Advance(options.IdleTimeout * 2);

        Assert.IsFalse(machine.IsDisposed, "its request holds it");
        release.SetResult();
        await request;
        Assert.AreEqual(RDWebKeptMachineStatus.Served, (await InvokeAsync(kept)).Status);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestThatWaitsForItsMachinePastItsDeadline_IsRefused_AndNeverRuns()
    {
        var time = new FakeTimeProvider();
        var held = new HeldMachine(stopsWhenCancelled: false);
        await using var kept = new RDWebKeptMachines(new ScriptedProgram(() => held.Machine), Options, time);
        var first = MakeAsync(kept);
        await held.Entered.Reader.ReadAsync(Token);

        var waiting = InvokeAsync(kept);
        time.Advance(Options.RequestTimeout);

        var answer = await waiting;
        Assert.AreEqual(RDWebKeptMachineStatus.Served, answer.Status);
        Assert.AreEqual(ExecutionOutcome.Refused, answer.Result?.Outcome);
        Assert.HasCount(1, held.Machine.Invocations);
        held.Release.SetResult();
        await first;
        Assert.AreEqual(1, kept.Count, "a refused request does not end the machine");
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestCancelledWhileItWaits_DoesNotRun()
    {
        var held = new HeldMachine();
        await using var kept = new RDWebKeptMachines(new ScriptedProgram(() => held.Machine), Options);
        var first = MakeAsync(kept);
        await held.Entered.Reader.ReadAsync(Token);

        using var cancelled = new CancellationTokenSource();
        var waiting = kept.InvokeAsync(Game, Invocation, makesMachine: false, cancelled.Token);
        await cancelled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => waiting);

        held.Release.SetResult();
        await first;
        await InvokeAsync(kept);
        Assert.HasCount(2, held.Machine.Invocations, "the cancelled request never reached the machine");
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ARequestWhoseMachineDoesNotStopAfterItsDeadline_AnswersInterrupted_AndItsMachineIsDisposedOnceItEnds(bool endsWithAnException)
    {
        var time = new FakeTimeProvider();
        var stuck = new HeldMachine(stopsWhenCancelled: false);
        await using var kept = new RDWebKeptMachines(new ScriptedProgram(() => stuck.Machine), Options, time);

        var request = MakeAsync(kept);
        await stuck.Entered.Reader.ReadAsync(Token);
        time.Advance(Options.RequestTimeout + Options.StopTimeout);
        var answer = await request;

        Assert.AreEqual(ExecutionOutcome.Interrupted, answer.Result?.Outcome);
        Assert.AreEqual(RDWebKeptMachineStatus.NoMachine, (await InvokeAsync(kept)).Status);
        Assert.IsFalse(stuck.Machine.IsDisposed, "an abandoned machine is disposed only once it ends");
        if (endsWithAnException)
        {
            stuck.Release.SetException(new InvalidOperationException("the session failed"));
        }
        else
        {
            stuck.Release.SetResult();
        }

        await stuck.Machine.AssertDisposedAsync("an abandoned machine is disposed once it ends", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task DisposingTheRegistry_DisposesAFreeMachineNow_AndABusyOneOnceItsRequestEnds()
    {
        var held = new HeldMachine();
        var free = Answering(ProgramInvocationResult.Completed());
        var made = 0;
        var kept = new RDWebKeptMachines(new ScriptedProgram(() => Interlocked.Increment(ref made) == 1 ? free : held.Machine), Options);
        await MakeAsync(kept, "game-1");
        var request = MakeAsync(kept, "game-2");
        await held.Entered.Reader.ReadAsync(Token);

        await kept.DisposeAsync();

        Assert.IsTrue(free.IsDisposed);
        Assert.IsFalse(held.Machine.IsDisposed, "a machine serving a request is disposed once it ends");
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => InvokeAsync(kept, "game-1"));
        held.Release.SetResult();
        await request;
        await held.Machine.AssertDisposedAsync("a machine serving a request is disposed once it ends", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineAbandonedOnceTheRegistryIsDisposed_IsDisposedOnlyOnceItEnds()
    {
        // the registry and the request each let go of the machine, in either order: several machines, so that a second disposal does not go unseen.
        var time = new FakeTimeProvider();
        var stuck = Enumerable.Range(0, 20).Select(_ => new HeldMachine(stopsWhenCancelled: false)).ToArray();
        var made = 0;
        var kept = new RDWebKeptMachines(new ScriptedProgram(() => stuck[made++].Machine), Options, time);
        var requests = stuck.Select((_, game) => MakeAsync(kept, $"game-{game}")).ToArray();
        foreach (var machine in stuck)
        {
            await machine.Entered.Reader.ReadAsync(Token);
        }

        await kept.DisposeAsync();
        time.Advance(Options.RequestTimeout + Options.StopTimeout);
        foreach (var answer in await Task.WhenAll(requests))
        {
            Assert.AreEqual(ExecutionOutcome.Interrupted, answer.Result?.Outcome);
        }

        foreach (var machine in stuck)
        {
            machine.Release.SetResult();
            await machine.Machine.AssertDisposedAsync("an abandoned machine is disposed once it ends", Token);
        }

        Assert.IsTrue(stuck.All(machine => !machine.Machine.WasDisposedWhileItRan && machine.Machine.Disposals == 1));
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DisposingTheRegistry_WaitsForAMachineItIsDisposing(bool idle)
    {
        var time = new FakeTimeProvider();
        var ending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = ResultOf(idle ? ExecutionOutcome.Completed : ExecutionOutcome.Halted);
        var kept = new RDWebKeptMachines(new ScriptedProgram(() => new ScriptedMachine(_ => result) { Ending = ending.Task }), Options, time);
        await MakeAsync(kept);
        time.Advance(Options.IdleTimeout);
        Assert.AreEqual(0, kept.Count, "its request, or its idle timeout, ended the machine");

        var disposing = kept.DisposeAsync().AsTask();
        Assert.IsFalse(disposing.IsCompleted, "the machine is still being disposed");

        ending.SetResult();
        await disposing.WaitAsync(Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task DisposingTheRegistry_WaitsForAnIdleMachineItIsTaking()
    {
        // the idle timer's disposal is held: the machine has left the registry by then, and its own disposal has not begun.
        using var time = new HeldTimerProvider();
        var maker = Completing();
        var kept = new RDWebKeptMachines(maker, Options, time);
        await MakeAsync(kept);
        time.Holds = true;
        var advancing = Task.Run(() => time.Advance(Options.IdleTimeout), Token);
        await time.Held.WaitAsync(Token);

        var disposing = kept.DisposeAsync().AsTask();
        Assert.AreEqual(0, kept.Count);
        Assert.IsFalse(disposing.IsCompleted || maker[0].IsDisposed, "the machine is the registry's own work");

        time.Release();
        await Task.WhenAll(advancing, disposing).WaitAsync(Token);
        Assert.AreEqual(1, maker[0].Disposals);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineIdlePastItsIdleTimeout_IsEndedByAResetWithADeadline_AndDisposedOnceItIsCut()
    {
        var time = new FakeTimeProvider();
        var terminate = new ResetThatWaits(stopsWhenCancelled: true);
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()) { Reset = terminate.ResetAsync });
        await using var kept = new RDWebKeptMachines(maker, Options, time);
        await MakeAsync(kept);

        time.Advance(Options.IdleTimeout);
        var token = await terminate.EnteredAsync(Token);

        Assert.IsFalse(token.IsCancellationRequested);
        Assert.IsFalse(maker[0].IsDisposed, "its Class_Terminate has not ended");
        time.Advance(Options.ResetTimeout);
        await maker[0].AssertDisposedAsync("a reset cut short ends the machine", Token);
        Assert.IsTrue(token.IsCancellationRequested);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineWhoseRequestEndsIt_IsEndedByAResetWithADeadline()
    {
        var time = new FakeTimeProvider();
        var terminate = new ResetThatWaits(stopsWhenCancelled: true);
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ResultOf(ExecutionOutcome.Halted)) { Reset = terminate.ResetAsync });
        await using var kept = new RDWebKeptMachines(maker, Options, time);
        await MakeAsync(kept);

        var token = await terminate.EnteredAsync(Token);
        time.Advance(Options.ResetTimeout);

        await maker[0].AssertDisposedAsync("a reset cut short ends the machine", Token);
        Assert.IsTrue(token.IsCancellationRequested);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task DisposingTheRegistry_EndsEachFreeMachineByAResetWithADeadline_AllTogether()
    {
        var time = new FakeTimeProvider();
        var terminate = new ResetThatWaits(stopsWhenCancelled: false);
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()) { Reset = terminate.ResetAsync });
        var kept = new RDWebKeptMachines(maker, Options, time);
        await MakeAsync(kept, "game-1");
        await MakeAsync(kept, "game-2");
        await MakeAsync(kept, "game-3");

        var disposing = kept.DisposeAsync().AsTask();
        await terminate.EnteredAsync(Token);
        Assert.IsFalse(disposing.IsCompleted);
        time.Advance(Options.ResetTimeout + Options.StopTimeout);

        await disposing.WaitAsync(Token);
        Assert.IsTrue(maker.Made.All(machine => machine.Resets == 1), "every machine was reset at once, none after another's deadline");
        Assert.IsTrue(maker.Made.All(machine => !machine.IsDisposed), "a machine that has not stopped is disposed only once it ends");
        terminate.Release.SetResult(true);
        foreach (var machine in maker.Made)
        {
            await machine.AssertDisposedAsync("an abandoned machine is disposed once its reset ends", Token);
        }
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AMachineWhoseResetFailsOrAnswersFalseAsItEnds_IsDisposed(bool throws)
    {
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed())
        {
            Reset = _ => throws ? throw new InvalidOperationException("the reset failed") : Task.FromResult(false),
        });
        var kept = new RDWebKeptMachines(maker, Options);
        await MakeAsync(kept);

        await kept.DisposeAsync();

        Assert.AreEqual(1, maker[0].Disposals);
    }

    [TestMethod]
    [DataRow(nameof(RDWebKeptMachinesOptions.MaxMachines))]
    [DataRow(nameof(RDWebKeptMachinesOptions.IdleTimeout))]
    [DataRow(nameof(RDWebKeptMachinesOptions.RequestTimeout))]
    [DataRow(nameof(RDWebKeptMachinesOptions.StopTimeout))]
    [DataRow("IdleTimeoutMax")]
    [DataRow("IdleTimeoutOverLongest")]
    [DataRow("RequestTimeoutMax")]
    [DataRow("StopTimeoutMax")]
    [DataRow("RequestAndStopOverLongest")]
    [DataRow(nameof(RDWebKeptMachinesOptions.ResetTimeout))]
    [DataRow("ResetTimeoutMax")]
    [DataRow("ResetAndStopOverLongest")]
    public void ARegistryWithALimitThatIsOutOfRange_IsRefused(string limit)
    {
        var options = limit switch
        {
            nameof(RDWebKeptMachinesOptions.MaxMachines) => Options with { MaxMachines = 0 },
            nameof(RDWebKeptMachinesOptions.IdleTimeout) => Options with { IdleTimeout = TimeSpan.Zero },
            nameof(RDWebKeptMachinesOptions.RequestTimeout) => Options with { RequestTimeout = TimeSpan.Zero },
            nameof(RDWebKeptMachinesOptions.StopTimeout) => Options with { StopTimeout = TimeSpan.Zero },
            "IdleTimeoutMax" => Options with { IdleTimeout = TimeSpan.MaxValue },
            "IdleTimeoutOverLongest" => Options with { IdleTimeout = MachineDeadline.Longest + TimeSpan.FromMilliseconds(1) },
            "RequestTimeoutMax" => Options with { RequestTimeout = TimeSpan.MaxValue },
            "StopTimeoutMax" => Options with { StopTimeout = TimeSpan.MaxValue },
            nameof(RDWebKeptMachinesOptions.ResetTimeout) => Options with { ResetTimeout = TimeSpan.Zero },
            "ResetTimeoutMax" => Options with { ResetTimeout = TimeSpan.MaxValue },
            "ResetAndStopOverLongest" => Options with { ResetTimeout = MachineDeadline.Longest, StopTimeout = TimeSpan.FromMilliseconds(1) },
            _ => Options with { RequestTimeout = MachineDeadline.Longest, StopTimeout = TimeSpan.FromMilliseconds(1) },
        };

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new RDWebKeptMachines(Completing(), options));
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task TheLongestTimeoutsThatCount_AreAccepted_AndARequestCompletesAndLeavesItsMachineIdle()
    {
        var options = Options with { IdleTimeout = MachineDeadline.Longest, RequestTimeout = MachineDeadline.Longest - Options.StopTimeout };
        await using var kept = new RDWebKeptMachines(Completing(), options, new FakeTimeProvider());

        var made = await MakeAsync(kept);
        var later = await InvokeAsync(kept);

        Assert.AreEqual(ExecutionOutcome.Completed, made.Result?.Outcome);
        Assert.AreEqual(ExecutionOutcome.Completed, later.Result?.Outcome);
    }

    private sealed class WarningLog : ILogger
    {
        public ConcurrentQueue<string> Warnings { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Enqueue(formatter(state, exception));
            }
        }
    }

    private static ProgramInvocationResult ResultOf(ExecutionOutcome outcome) => outcome switch
    {
        ExecutionOutcome.Completed => ProgramInvocationResult.Completed(),
        ExecutionOutcome.RuntimeError => ProgramInvocationResult.RuntimeError(11, "Division by zero", "VBR00011"),
        _ => ProgramInvocationResult.Ended(outcome, "It ended."),
    };

    // a clock that holds the disposal of its timers once Holds is set, until the test releases it.
    private sealed class HeldTimerProvider : FakeTimeProvider, IDisposable
    {
        private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _release = new(false);

        public bool Holds { get; set; }

        public Task Held => _held.Task;

        public void Release() => _release.Set();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => new Timer(this, base.CreateTimer(callback, state, dueTime, period));

        public void Dispose() => _release.Set();

        private sealed class Timer(HeldTimerProvider time, ITimer timer) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

            public void Dispose()
            {
                if (time.Holds)
                {
                    time._held.TrySetResult();
                    time._release.Wait();
                }

                timer.Dispose();
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    // a clock whose timers' callbacks run when the test lets them, once Late is set, as a thread pool with no free thread runs them.
    private sealed class LateTimeProvider : FakeTimeProvider
    {
        private readonly ConcurrentQueue<Action> _waiting = new();

        public bool Late { get; set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => base.CreateTimer(passed =>
            {
                if (Late)
                {
                    _waiting.Enqueue(() => callback(passed));
                }
                else
                {
                    callback(passed);
                }
            }, state, dueTime, period);

        // runs the callbacks that wait, and says how many there were.
        public int RunLate()
        {
            Late = false;
            var run = 0;
            for (; _waiting.TryDequeue(out var callback); run++)
            {
                callback();
            }

            return run;
        }
    }
}
