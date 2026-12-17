using Microsoft.Extensions.Time.Testing;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Machines;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace RDCore.Web.Tests.Machines;

/// <summary>
/// The pool of the machines of a program (<see cref="RDWebMachinePool"/>): one request per machine at a time, a reset after each, recycling, deadlines and
/// growth. What runs at once is set by the test (each held machine keeps its invocation until the test releases it), and every deadline runs on a fake clock
/// that only the test moves, so no outcome depends on timing.
/// </summary>
[TestClass]
public sealed class RDWebMachinePoolTests
{
    private static readonly ProgramInvocation Invocation = new("OrdersController", "GetOrder", ImmutableDictionary<string, JsonNode?>.Empty);

    private static readonly RDWebMachinePoolOptions OneMachine = new() { MinMachines = 1, MaxMachines = 1 };

    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Token => TestContext.CancellationToken;

    private static ScriptedMachine Answering(ProgramInvocationResult result) => new(_ => result);

    // a request to the pool, which the test's own hang guard (its token) ends if a broken pool never answers it.
    private Task<ProgramInvocationResult> InvokeAsync(RDWebMachinePool pool) => pool.InvokeAsync(Invocation, Token).WaitAsync(Token);

    // the answer of a request that has all it needs to run: the wait is bounded far beyond any answer, so that a request left waiting fails the test.
    private async Task<ProgramInvocationResult> AnswerOfAsync(Task<ProgramInvocationResult> request)
    {
        Assert.AreSame(request, await Task.WhenAny(request, Task.Delay(TimeSpan.FromSeconds(30), Token)), "the request is left waiting");
        return await request;
    }

    private Task<RDWebMachinePool> StartAsync(ScriptedProgram maker, RDWebMachinePoolOptions options, TimeProvider? time = null)
        => RDWebMachinePool.StartAsync(maker, options, Token, time);

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task APoolOfOneMachine_RunsASecondRequestOnlyOnceTheFirstHasReturned()
    {
        var held = new HeldMachine();
        await using var pool = await StartAsync(new ScriptedProgram(() => held.Machine), OneMachine);

        var first = InvokeAsync(pool);
        await held.Entered.Reader.ReadAsync(Token);
        var second = InvokeAsync(pool);

        Assert.HasCount(1, held.Machine.Invocations, "the second request waits for the machine");
        held.Release.SetResult();
        await Task.WhenAll(first, second);

        Assert.HasCount(2, held.Machine.Invocations);
        Assert.AreEqual(1, held.MostAtOnce);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task APoolOfTwoMachines_RunsTwoRequestsAtOnce_EachOnAMachineOfItsOwn()
    {
        var held = new ConcurrentQueue<HeldMachine>();
        var entered = Channel.CreateUnbounded<bool>();
        await using var pool = await StartAsync(new ScriptedProgram(() =>
        {
            var machine = new HeldMachine(entered: entered);
            held.Enqueue(machine);
            return machine.Machine;
        }), new RDWebMachinePoolOptions { MinMachines = 2, MaxMachines = 2 });

        var first = InvokeAsync(pool);
        var second = InvokeAsync(pool);
        await entered.Reader.ReadAsync(Token);
        await entered.Reader.ReadAsync(Token);

        foreach (var machine in held)
        {
            machine.Release.SetResult();
        }

        await Task.WhenAll(first, second);
        Assert.IsTrue(held.All(machine => machine.MostAtOnce == 1 && machine.Machine.Invocations.Count == 1));
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ThePool_MakesAMachineForARequestThatFindsNoneIdle_UpToItsMaximum()
    {
        var held = new ConcurrentQueue<HeldMachine>();
        var entered = Channel.CreateUnbounded<bool>();
        var maker = new ScriptedProgram(() =>
        {
            var machine = new HeldMachine(entered: entered);
            held.Enqueue(machine);
            return machine.Machine;
        });
        await using var pool = await StartAsync(maker, new RDWebMachinePoolOptions { MinMachines = 1, MaxMachines = 2 });

        var first = InvokeAsync(pool);
        var second = InvokeAsync(pool);
        var third = InvokeAsync(pool);
        await entered.Reader.ReadAsync(Token);
        await entered.Reader.ReadAsync(Token);

        Assert.IsFalse(third.IsCompleted, "the third request waits: the pool holds its maximum");
        Assert.HasCount(2, maker.Made);
        Assert.AreEqual(2, pool.Size);
        held.First().Release.SetResult();
        held.Last().Release.SetResult();
        await Task.WhenAll(first, second, third);
        Assert.AreEqual(3, held.Sum(machine => machine.Machine.Invocations.Count));
        Assert.HasCount(2, maker.Made);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestThatWaits_MakesAMachine_WhenTheOneItWaitsForGoesAndCannotBeReplaced()
    {
        var held = new HeldMachine();
        var makes = 0;
        var maker = new ScriptedProgram(() => Interlocked.Increment(ref makes) switch
        {
            1 => held.Machine,
            2 or 4 => throw new InvalidOperationException("no session"),
            _ => Answering(ProgramInvocationResult.Completed()),
        });
        await using var pool = await StartAsync(maker, OneMachine with { RecycleAfter = 1 });
        var first = InvokeAsync(pool);
        await held.Entered.Reader.ReadAsync(Token);

        var waiting = InvokeAsync(pool);
        held.Release.SetResult();
        await first;

        Assert.AreEqual(ExecutionOutcome.Completed, (await AnswerOfAsync(waiting)).Outcome);
        Assert.HasCount(1, maker[1].Invocations);

        // the machine it made went too, and its replacement failed: the place is whole, and the next request makes one.
        Assert.AreEqual(ExecutionOutcome.Completed, (await AnswerOfAsync(InvokeAsync(pool))).Outcome);
        Assert.HasCount(1, maker[2].Invocations);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestThatWaits_MakesAMachine_WhenTheRequestThatWasMakingOneIsCancelled()
    {
        var making = Channel.CreateUnbounded<bool>();
        var makes = 0;
        var maker = new ScriptedProgram(() => Answering(ProgramInvocationResult.Completed()))
        {
            Making = token =>
            {
                making.Writer.TryWrite(true);
                return Interlocked.Increment(ref makes) == 1 ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask;
            },
        };
        await using var pool = await StartAsync(maker, new RDWebMachinePoolOptions { MinMachines = 0, MaxMachines = 1 });
        using var cancelled = new CancellationTokenSource();
        var first = pool.InvokeAsync(Invocation, cancelled.Token);
        await making.Reader.ReadAsync(Token);

        var waiting = InvokeAsync(pool);
        await cancelled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => first);

        Assert.AreEqual(ExecutionOutcome.Completed, (await AnswerOfAsync(waiting)).Outcome);
        Assert.AreEqual(1, pool.Size);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task RequestsThatWait_AreServedInTheOrderTheyArrived_WhenAMachineGoesAndCannotBeReplaced()
    {
        var served = new ConcurrentQueue<string>();
        var (pool, machineGoes) = await StartWithAMachineThatGoesAsync(served);
        var first = RequestAsync(pool, "first");
        var waiting = new List<Task> { RequestAsync(pool, "A"), RequestAsync(pool, "B") };
        using (new HeldThreadPool())
        {
            // A has the place that the machine left, and no thread to take it on yet, as C arrives.
            machineGoes.SetResult();
            Assert.AreEqual(0, pool.Size, "a place with no machine in it is not a machine");
            waiting.Add(RequestAsync(pool, "C"));
        }

        await Task.WhenAll([first, .. waiting]).WaitAsync(Token);
        CollectionAssert.AreEqual(new[] { "A", "B", "C" }, served.ToArray());
        Assert.AreEqual(1, pool.Size);
        await pool.DisposeAsync();
    }

    // a request cancelled before the place is left is out of the line, and one cancelled after has the place, and passes it on.
    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ARequestCancelledAsItIsHandedAPlace_MakesNoMachine_AndTheNextThatWaitsMakesOne(bool cancelledFirst)
    {
        var served = new ConcurrentQueue<string>();
        var (pool, machineGoes) = await StartWithAMachineThatGoesAsync(served);
        using var cancelled = new CancellationTokenSource();
        var first = RequestAsync(pool, "first");
        var handed = RequestAsync(pool, "A", cancelled.Token);
        var next = RequestAsync(pool, "B");
        using (new HeldThreadPool())
        {
            Action[] steps = [machineGoes.SetResult, cancelled.Cancel];
            foreach (var step in cancelledFirst ? steps.Reverse() : steps)
            {
                step();
            }
        }

        await Assert.ThrowsAsync<OperationCanceledException>(() => handed);
        Assert.AreEqual(ExecutionOutcome.Completed, (await AnswerOfAsync(next)).Outcome);
        await first;
        CollectionAssert.AreEqual(new[] { "B" }, served.ToArray());
        Assert.AreEqual(1, pool.Size);
        await pool.DisposeAsync();
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestHandedAPlaceOfADisposedPool_MakesNoMachine()
    {
        var served = new ConcurrentQueue<string>();
        var (pool, machineGoes) = await StartWithAMachineThatGoesAsync(served);
        var first = RequestAsync(pool, "first");
        var handed = RequestAsync(pool, "A");
        Task disposing;
        using (new HeldThreadPool())
        {
            machineGoes.SetResult();
            disposing = pool.DisposeAsync().AsTask();
        }

        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => handed);
        await Task.WhenAll(first, disposing).WaitAsync(Token);
        Assert.IsEmpty(served);
        Assert.AreEqual(0, pool.Size);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task PlacesLeftWhileNoRequestWaits_AreEachFilledOnce()
    {
        var entered = Channel.CreateUnbounded<bool>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var makes = 0;
        var maker = new ScriptedProgram(() => Interlocked.Increment(ref makes) <= 2
            ? throw new InvalidOperationException("no session")
            : new ScriptedMachine(async (_, _) =>
            {
                entered.Writer.TryWrite(true);
                await release.Task;
                return ProgramInvocationResult.Completed();
            }));
        await using var pool = await StartAsync(maker, new RDWebMachinePoolOptions { MinMachines = 0, MaxMachines = 2 });
        using (new HeldThreadPool())
        {
            _ = InvokeAsync(pool).ContinueWith(failed => failed.Exception, Token, TaskContinuationOptions.None, TaskScheduler.Default);
            _ = InvokeAsync(pool).ContinueWith(failed => failed.Exception, Token, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        Assert.AreEqual(2, makes);
        Task<ProgramInvocationResult>[] requests = [InvokeAsync(pool), InvokeAsync(pool), InvokeAsync(pool)];
        Assert.AreEqual(2, entered.Reader.Count, "each place has a machine, and the third request waits");
        Assert.AreEqual(2, pool.Size);
        release.SetResult();
        foreach (var request in requests)
        {
            Assert.AreEqual(ExecutionOutcome.Completed, (await AnswerOfAsync(request)).Outcome);
        }

        Assert.HasCount(2, maker.Made);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestCancelledBeforeItsDeadlinePasses_IsCancelled_AndNotRefused()
    {
        var time = new FakeTimeProvider();
        var held = new HeldMachine(stopsWhenCancelled: false);
        await using var pool = await StartAsync(new ScriptedProgram(() => held.Machine), OneMachine, time);
        var first = InvokeAsync(pool);
        await held.Entered.Reader.ReadAsync(Token);
        using var cancelled = new CancellationTokenSource();
        var waiting = pool.InvokeAsync(Invocation, cancelled.Token);
        Action cancel = cancelled.Cancel;
        using (new HeldThreadPool())
        {
            cancel();
            time.Advance(OneMachine.RequestTimeout);
        }

        await Assert.ThrowsAsync<OperationCanceledException>(() => waiting);
        held.Release.SetResult();
        await first;
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestCancelledWhileItWaits_DoesNotRun_AndTheMachineServesTheNextOne()
    {
        var held = new HeldMachine();
        await using var pool = await StartAsync(new ScriptedProgram(() => held.Machine), OneMachine);
        var first = InvokeAsync(pool);
        await held.Entered.Reader.ReadAsync(Token);

        using var cancelled = new CancellationTokenSource();
        var waiting = pool.InvokeAsync(Invocation, cancelled.Token);
        await cancelled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => waiting);

        held.Release.SetResult();
        await first;
        await InvokeAsync(pool);
        Assert.HasCount(2, held.Machine.Invocations, "the cancelled request never reached the machine");
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AfterEachRequest_TheMachineIsReset_BeforeItServesTheNextOne()
    {
        var log = new ConcurrentQueue<string>();
        var machine = new ScriptedMachine(_ =>
        {
            log.Enqueue("invoke");
            return ProgramInvocationResult.Completed();
        })
        {
            Reset = _ =>
            {
                log.Enqueue("reset");
                return Task.FromResult(true);
            },
        };
        await using var pool = await StartAsync(new ScriptedProgram(() => machine), OneMachine);

        await InvokeAsync(pool);
        await InvokeAsync(pool);

        CollectionAssert.AreEqual(new[] { "invoke", "reset", "invoke" }, log.Take(3).ToArray());
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(ExecutionOutcome.Completed)]
    [DataRow(ExecutionOutcome.RuntimeError)]
    [DataRow(ExecutionOutcome.Halted)]
    [DataRow(ExecutionOutcome.NotFound)]
    public async Task AMachineWhoseRequestEndedNormally_IsResetAndServesTheNextOne(ExecutionOutcome outcome)
    {
        var maker = new ScriptedProgram(() => Answering(ResultOf(outcome)));
        await using var pool = await StartAsync(maker, OneMachine);

        await InvokeAsync(pool);
        await InvokeAsync(pool);

        Assert.HasCount(1, maker.Made);
        Assert.HasCount(2, maker[0].Invocations);
        Assert.IsFalse(maker[0].IsDisposed);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(ExecutionOutcome.Interrupted)]
    [DataRow(ExecutionOutcome.Suspended)]
    [DataRow(ExecutionOutcome.Refused)]
    public async Task AMachineWhoseRequestDidNotEnd_IsRecycled_AndAnotherServesTheNextOne(ExecutionOutcome outcome)
    {
        var maker = new ScriptedProgram(() => Answering(ResultOf(outcome)));
        await using var pool = await StartAsync(maker, OneMachine);

        await InvokeAsync(pool);
        await InvokeAsync(pool);

        // the second request's machine is recycled too, so a third may be made already.
        Assert.IsTrue(maker.Made.Count >= 2, "the second request ran on another machine");
        Assert.HasCount(1, maker[1].Invocations);
        Assert.AreEqual(0, maker[0].Resets, "a recycled machine is not reset");
        await maker[0].AssertDisposedAsync("a recycled machine is disposed", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineWhoseInvocationThrows_IsRecycled_AndAnotherServesTheNextOne()
    {
        var calls = 0;
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ =>
            Interlocked.Increment(ref calls) == 1 ? throw new InvalidOperationException("the session failed") : ProgramInvocationResult.Completed()));
        await using var pool = await StartAsync(maker, OneMachine);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => InvokeAsync(pool));
        var result = await InvokeAsync(pool);

        Assert.AreEqual(ExecutionOutcome.Completed, result.Outcome);
        Assert.HasCount(2, maker.Made, "the second request ran on another machine");
        Assert.HasCount(1, maker[1].Invocations);
        await maker[0].AssertDisposedAsync("a recycled machine is disposed", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachine_IsRecycledOnceItHasServedRecycleAfterRequests()
    {
        var maker = new ScriptedProgram(() => Answering(ProgramInvocationResult.Completed()));
        await using var pool = await StartAsync(maker, OneMachine with { RecycleAfter = 2 });

        for (var request = 0; request < 3; request++)
        {
            await InvokeAsync(pool);
        }

        Assert.HasCount(2, maker.Made, "the third request ran on another machine");
        Assert.HasCount(2, maker[0].Invocations);
        Assert.HasCount(1, maker[1].Invocations);
        Assert.AreEqual(1, maker[0].Resets, "reset between its two requests, not after its last");
        await maker[0].AssertDisposedAsync("a recycled machine is disposed", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AMachineWhoseResetDoesNotComplete_IsRecycled(bool resetThrows)
    {
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed())
        {
            Reset = _ => resetThrows ? Task.FromException<bool>(new InvalidOperationException("Terminate failed")) : Task.FromResult(false),
        });
        await using var pool = await StartAsync(maker, OneMachine);

        await InvokeAsync(pool);
        await InvokeAsync(pool);

        // the second machine's reset fails too, so a third may be made already.
        Assert.IsTrue(maker.Made.Count >= 2, "the second request ran on another machine");
        Assert.HasCount(1, maker[1].Invocations);
        await maker[0].AssertDisposedAsync("a recycled machine is disposed", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AResetPastItsDeadline_IsCancelled_AndAMachineThatThenDoesNotStop_IsAbandonedAndReplaced()
    {
        var time = new FakeTimeProvider();
        var options = OneMachine;
        var resetting = Channel.CreateUnbounded<CancellationToken>();
        var stuck = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resets = 0;
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed())
        {
            Reset = token =>
            {
                if (Interlocked.Increment(ref resets) > 1)
                {
                    return Task.FromResult(true);
                }

                resetting.Writer.TryWrite(token);
                return stuck.Task;
            },
        });
        await using var pool = await StartAsync(maker, options, time);
        try
        {
            await InvokeAsync(pool);
            var resetToken = await resetting.Reader.ReadAsync(Token);
            time.Advance(options.ResetTimeout);
            Assert.IsTrue(resetToken.IsCancellationRequested, "the reset's deadline cancels it");
            time.Advance(options.StopTimeout);
            await InvokeAsync(pool);

            Assert.AreEqual(1, pool.Abandoned);
            Assert.AreEqual(1, pool.Size);
            Assert.HasCount(1, maker[1].Invocations);
            Assert.IsFalse(maker[0].IsDisposed, "an abandoned machine is disposed only once it ends");
        }
        finally
        {
            // a reset still held would hold the pool's disposal.
            stuck.TrySetResult(true);
        }

        await maker[0].AssertDisposedAsync("an abandoned machine is disposed once it ends", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestPastItsDeadline_IsCancelled_AndItsMachineRecycled()
    {
        var time = new FakeTimeProvider();
        var held = new ConcurrentQueue<HeldMachine>();
        var maker = new ScriptedProgram(() =>
        {
            var machine = new HeldMachine();
            held.Enqueue(machine);
            return machine.Machine;
        });
        await using var pool = await StartAsync(maker, OneMachine, time);

        var request = InvokeAsync(pool);
        await held.First().Entered.Reader.ReadAsync(Token);
        time.Advance(OneMachine.RequestTimeout);

        Assert.AreEqual(ExecutionOutcome.Interrupted, (await request).Outcome);
        await maker[0].AssertDisposedAsync("a recycled machine is disposed", Token);
        Assert.AreEqual(0, pool.Abandoned, "the machine stopped when it was cancelled");
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestWhoseMachineDoesNotStopAfterItsDeadline_AnswersInterrupted_AndItsMachineIsAbandonedAndReplaced()
    {
        var time = new FakeTimeProvider();
        var stuck = new HeldMachine(stopsWhenCancelled: false);
        var made = 0;
        var maker = new ScriptedProgram(() => Interlocked.Increment(ref made) == 1 ? stuck.Machine : Answering(ProgramInvocationResult.Completed()));
        await using var pool = await StartAsync(maker, OneMachine, time);

        var request = InvokeAsync(pool);
        await stuck.Entered.Reader.ReadAsync(Token);
        time.Advance(OneMachine.RequestTimeout + OneMachine.StopTimeout);
        var result = await request;
        await InvokeAsync(pool);

        Assert.AreEqual(ExecutionOutcome.Interrupted, result.Outcome);
        Assert.AreEqual(1, pool.Abandoned);
        Assert.HasCount(1, maker[1].Invocations);
        Assert.IsFalse(stuck.Machine.IsDisposed, "an abandoned machine is disposed only once it ends");
        stuck.Release.SetResult();
        await stuck.Machine.AssertDisposedAsync("an abandoned machine is disposed once it ends", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestThatWaitsForAMachinePastItsDeadline_IsRefused_AndNeverRuns()
    {
        var time = new FakeTimeProvider();
        var held = new HeldMachine(stopsWhenCancelled: false);
        await using var pool = await StartAsync(new ScriptedProgram(() => held.Machine), OneMachine, time);
        var first = InvokeAsync(pool);
        await held.Entered.Reader.ReadAsync(Token);

        var waiting = InvokeAsync(pool);
        time.Advance(OneMachine.RequestTimeout);

        Assert.AreEqual(ExecutionOutcome.Refused, (await waiting).Outcome);
        Assert.HasCount(1, held.Machine.Invocations);
        held.Release.SetResult();
        await first;
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task DisposingThePool_DisposesItsIdleMachines_AndOneServingARequestOnceItEnds()
    {
        var held = new HeldMachine();
        var idle = Answering(ProgramInvocationResult.Completed());
        var made = 0;
        var pool = await StartAsync(new ScriptedProgram(() => Interlocked.Increment(ref made) == 1 ? held.Machine : idle),
            new RDWebMachinePoolOptions { MinMachines = 2, MaxMachines = 2 });
        var request = InvokeAsync(pool);
        await held.Entered.Reader.ReadAsync(Token);

        await pool.DisposeAsync();

        Assert.IsTrue(idle.IsDisposed);
        Assert.IsFalse(held.Machine.IsDisposed, "a machine serving a request is disposed once it ends");
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => InvokeAsync(pool));
        held.Release.SetResult();
        await request;
        await held.Machine.AssertDisposedAsync("a machine serving a request is disposed once it ends", Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task DisposingThePool_DisposesEveryIdleMachine_WhenOneFailsAsItIsDisposed()
    {
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()) 
        {
            Ending = Task.FromException(new InvalidOperationException("the session failed as it ended")),
        });
        var pool = await StartAsync(maker, new RDWebMachinePoolOptions { MinMachines = 2, MaxMachines = 2 });

        await pool.DisposeAsync();

        Assert.IsTrue(maker.Made.All(machine => machine.IsDisposed));
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DisposingThePool_WaitsForTheMachineItIsMaking(bool abandoned)
    {
        var time = new FakeTimeProvider();
        var making = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stuck = new HeldMachine(stopsWhenCancelled: !abandoned);
        var makes = 0;
        var maker = new ScriptedProgram(() => Interlocked.Increment(ref makes) == 1 ? stuck.Machine : Answering(ProgramInvocationResult.Completed()))
        {
            Making = _ => Volatile.Read(ref makes) == 0 ? Task.CompletedTask : making.Task,
        };
        var pool = await StartAsync(maker, OneMachine, time);
        var request = InvokeAsync(pool);
        await stuck.Entered.Reader.ReadAsync(Token);
        time.Advance(OneMachine.RequestTimeout + (abandoned ? OneMachine.StopTimeout : TimeSpan.Zero));
        await request;

        var disposing = pool.DisposeAsync().AsTask();
        Assert.IsFalse(disposing.IsCompleted, "the machine that takes the place of the first one is being made");

        making.SetResult();
        await disposing.WaitAsync(Token);
        Assert.IsTrue(maker[1].IsDisposed);
        stuck.Release.TrySetResult();
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(ExecutionOutcome.Completed, DisplayName = "its reset")]
    [DataRow(ExecutionOutcome.Interrupted, DisplayName = "its disposal")]
    [DataRow(null, DisplayName = "its disposal, its invocation having thrown")]
    public async Task DisposingThePool_WaitsForAMachineThatIsReturned(ExecutionOutcome? outcome)
    {
        // the machine that takes the place of the first one holds nothing, so that only the first one is waited for.
        var ending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var makes = 0;
        var maker = new ScriptedProgram(() => Interlocked.Increment(ref makes) > 1
            ? Answering(ProgramInvocationResult.Completed())
            : new ScriptedMachine(_ => outcome is { } ended ? ResultOf(ended) : throw new InvalidOperationException("the session failed"))
            {
                Reset = _ => ending.Task,
                Ending = outcome is ExecutionOutcome.Completed ? Task.CompletedTask : ending.Task,
            });
        var pool = await StartAsync(maker, OneMachine);
        var request = InvokeAsync(pool);
        if (outcome is null)
        {
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => request);
        }

        await Task.WhenAny(request);
        var disposing = pool.DisposeAsync().AsTask();
        Assert.IsFalse(disposing.IsCompleted, "the machine is still the pool's own work");

        ending.SetResult(true);
        await disposing.WaitAsync(Token);
        Assert.IsTrue(maker.Made.All(machine => machine.IsDisposed));
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task DisposingThePoolFromTheMakingOfAMachine_WaitsForIt()
    {
        RDWebMachinePool? pool = null;
        Task? disposing = null;
        var waits = false;
        var makes = 0;
        var maker = new ScriptedProgram(() =>
        {
            if (Interlocked.Increment(ref makes) == 2)
            {
                // the pool is disposed while it makes the machine that takes the first one's place.
                disposing = pool!.DisposeAsync().AsTask();
                waits = !disposing.IsCompleted;
            }

            return Answering(ProgramInvocationResult.Completed());
        });
        pool = await StartAsync(maker, OneMachine with { RecycleAfter = 1 });

        await InvokeAsync(pool);
        await disposing!.WaitAsync(Token);

        Assert.IsTrue(waits, "the machine being made is the pool's own work");
        Assert.IsTrue(maker[0].IsDisposed);
        Assert.IsTrue(maker[1].IsDisposed, "a machine made once the pool is disposed is disposed too");
    }

    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(-1, 1)]
    [DataRow(2, 1)]
    public async Task APoolOfAnInvalidSize_IsRefused(int min, int max)
        => await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            StartAsync(new ScriptedProgram(() => Answering(ProgramInvocationResult.Completed())),
                new RDWebMachinePoolOptions { MinMachines = min, MaxMachines = max }));

    [TestMethod]
    [DataRow(nameof(RDWebMachinePoolOptions.RecycleAfter))]
    [DataRow(nameof(RDWebMachinePoolOptions.RequestTimeout))]
    [DataRow(nameof(RDWebMachinePoolOptions.StopTimeout))]
    [DataRow(nameof(RDWebMachinePoolOptions.ResetTimeout))]
    public async Task APoolWithALimitThatIsNotPositive_IsRefused(string limit)
    {
        var options = limit switch
        {
            nameof(RDWebMachinePoolOptions.RecycleAfter) => OneMachine with { RecycleAfter = 0 },
            nameof(RDWebMachinePoolOptions.RequestTimeout) => OneMachine with { RequestTimeout = TimeSpan.Zero },
            nameof(RDWebMachinePoolOptions.StopTimeout) => OneMachine with { StopTimeout = TimeSpan.Zero },
            _ => OneMachine with { ResetTimeout = TimeSpan.Zero },
        };

        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            StartAsync(new ScriptedProgram(() => Answering(ProgramInvocationResult.Completed())), options));
    }

    private static Task<ProgramInvocationResult> RequestAsync(RDWebMachinePool pool, string name, CancellationToken cancellationToken = default)
        => pool.InvokeAsync(Invocation with { Procedure = name }, cancellationToken);

    // a pool of one machine that goes when the test says so, on the test's own thread, and whose replacement cannot be made; any machine after that says
    // which requests it served, in their order.
    private async Task<(RDWebMachinePool Pool, TaskCompletionSource MachineGoes)> StartWithAMachineThatGoesAsync(ConcurrentQueue<string> served)
    {
        var goes = new TaskCompletionSource();
        var makes = 0;
        var pool = await StartAsync(new ScriptedProgram(() => Interlocked.Increment(ref makes) switch
        {
            1 => new ScriptedMachine(async (_, _) =>
            {
                await goes.Task;
                return ResultOf(ExecutionOutcome.Interrupted);
            }),
            2 => throw new InvalidOperationException("no session"),
            _ => new ScriptedMachine(invocation =>
            {
                served.Enqueue(invocation.Procedure);
                return ProgramInvocationResult.Completed();
            }),
        }), OneMachine);
        return (pool, goes);
    }

    private static ProgramInvocationResult ResultOf(ExecutionOutcome outcome) => outcome switch
    {
        ExecutionOutcome.Completed => ProgramInvocationResult.Completed(),
        ExecutionOutcome.RuntimeError => ProgramInvocationResult.RuntimeError(11, "Division by zero", "VBR00011"),
        _ => ProgramInvocationResult.Ended(outcome, "It ended."),
    };
}
