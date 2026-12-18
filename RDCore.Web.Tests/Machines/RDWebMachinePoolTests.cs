using Microsoft.Extensions.Time.Testing;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Machines;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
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
        var (pool, machineEnds, machineGoes, replacing) = await StartWithAMachineThatGoesAsync(served);
        var first = RequestAsync(pool, "first");
        var waiting = new List<Task> { RequestAsync(pool, "A"), RequestAsync(pool, "B") };
        machineEnds.SetResult();
        await replacing.WaitAsync(Token);
        using (new HeldThreadPool())
        {
            // A has the place that the machine left, and no thread to take it on yet, as C arrives.
            machineGoes();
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
        var (pool, machineEnds, machineGoes, replacing) = await StartWithAMachineThatGoesAsync(served);
        using var cancelled = new CancellationTokenSource();
        var first = RequestAsync(pool, "first");
        var handed = RequestAsync(pool, "A", cancelled.Token);
        var next = RequestAsync(pool, "B");
        machineEnds.SetResult();
        await replacing.WaitAsync(Token);
        using (new HeldThreadPool())
        {
            Action[] steps = [machineGoes, cancelled.Cancel];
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
        var (pool, machineEnds, machineGoes, replacing) = await StartWithAMachineThatGoesAsync(served);
        var first = RequestAsync(pool, "first");
        var handed = RequestAsync(pool, "A");
        machineEnds.SetResult();
        await replacing.WaitAsync(Token);
        Task disposing;
        using (new HeldThreadPool())
        {
            machineGoes();
            disposing = pool.DisposeAsync().AsTask();
        }

        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => handed);
        await Task.WhenAll(first, disposing).WaitAsync(Token);
        Assert.IsEmpty(served);
        Assert.AreEqual(0, pool.Size);
    }

    // a pool of two machines, both busy: the first goes when the test says (MachineEnds), the second runs on (Survivor). Each making after the two first
    // fails, for the first FailedMakings of them, and each of the first two failures waits, parked, on Failures until the test resumes it; Handled is
    // released each time the pool has dealt with a failure. The requests that wait are made after the two that hold the machines.
    private sealed class LostMachine
    {
        public required RDWebMachinePool Pool { get; init; }

        public required TaskCompletionSource MachineEnds { get; init; }

        public required HeldMachine Survivor { get; init; }

        public required Channel<ParkedMaking> Failures { get; init; }

        public required SemaphoreSlim Handled { get; init; }

        public required Task<ProgramInvocationResult>[] Waiting { get; init; }
    }

    private async Task<LostMachine> StartWithALostMachineAsync(int waiting, int failedMakings, TimeProvider? time = null)
    {
        var ends = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lostEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var survivor = new HeldMachine(stopsWhenCancelled: false);
        var failures = Channel.CreateUnbounded<ParkedMaking>();
        var made = 0;
        var calls = 0;
        var maker = new ScriptedProgram(() => Interlocked.Increment(ref made) switch
        {
            1 => new ScriptedMachine(async (_, _) =>
            {
                lostEntered.SetResult();
                await ends.Task;
                return ResultOf(ExecutionOutcome.Interrupted);
            }),
            2 => survivor.Machine,
            _ => Answering(ProgramInvocationResult.Completed()),
        })
        {
            Making = async _ =>
            {
                if (Interlocked.Increment(ref calls) is var call and > 2 && call - 2 <= failedMakings)
                {
                    // the first two failures are the test's to let through: the replacement's, then the request's that has its place (WaitsAgainAsync).
                    if (call - 2 <= 2)
                    {
                        await new ParkedMaking(failures.Writer);
                    }

                    throw new InvalidOperationException("no session");
                }
            },
        };
        var pool = await StartAsync(maker, new RDWebMachinePoolOptions { MinMachines = 2, MaxMachines = 2 }, time);
        var handled = new SemaphoreSlim(0);
        pool.FailedMakingHandled = () => handled.Release();
        _ = pool.InvokeAsync(Invocation, Token);
        await lostEntered.Task.WaitAsync(Token);
        _ = pool.InvokeAsync(Invocation, Token);
        await survivor.Entered.Reader.ReadAsync(Token);
        var requests = Enumerable.Range(0, waiting).Select(_ => pool.InvokeAsync(Invocation, Token)).ToArray();
        return new LostMachine { Pool = pool, MachineEnds = ends, Survivor = survivor, Failures = failures, Handled = handled, Waiting = requests };
    }

    // the replacement fails, and the request that waits first has its place, fails to make a machine too, and waits again: the pool holds the one machine
    // that runs. Each failure is let through once it is parked, and the test goes on once the pool has dealt with it (the place given up, or kept), on
    // whichever thread it did.
    private async Task WaitsAgainAsync(LostMachine lost)
    {
        for (var failure = 0; failure < 2; failure++)
        {
            (await lost.Failures.Reader.ReadAsync(Token)).Resume();
            await lost.Handled.WaitAsync(Token);
        }
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task RequestsThatWait_AreServedByAMachineThatStillRuns_WhenNoOtherCanBeMade()
    {
        var lost = await StartWithALostMachineAsync(waiting: 3, failedMakings: int.MaxValue);
        await using var pool = lost.Pool;

        lost.MachineEnds.SetResult();
        // the replacement fails, and the request that waits first has the place: it fails to make a machine, and waits again.
        await WaitsAgainAsync(lost);
        lost.Survivor.Release.SetResult();

        foreach (var request in lost.Waiting)
        {
            Assert.AreEqual(ExecutionOutcome.Completed, (await AnswerOfAsync(request)).Outcome);
        }

        Assert.HasCount(4, lost.Survivor.Machine.Invocations);
        Assert.AreEqual(1, pool.Size);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task APoolThatLostAMachine_MakesOneAgain_ForTheNextRequestThatFindsNoneIdle()
    {
        var lost = await StartWithALostMachineAsync(waiting: 1, failedMakings: 2);
        await using var pool = lost.Pool;
        lost.MachineEnds.SetResult();
        await WaitsAgainAsync(lost);
        Assert.AreEqual(1, pool.Size);

        // the survivor is busy, the failures are over: a request makes a machine of its own, and runs while the survivor does.
        var result = await AnswerOfAsync(InvokeAsync(pool));

        Assert.AreEqual(ExecutionOutcome.Completed, result.Outcome);
        Assert.AreEqual(2, pool.Size);
        // the machine the request made returns to the pool as the request ends, and goes to the request that waited longest, while the survivor still
        // runs: when it is served is not the answer's to say, so the test waits for it.
        Assert.AreEqual(ExecutionOutcome.Completed, (await AnswerOfAsync(lost.Waiting[0])).Outcome);
        Assert.HasCount(1, lost.Survivor.Machine.Invocations, "the request that waited was not served by the survivor");
        Assert.AreEqual(2, pool.Size);
        lost.Survivor.Release.SetResult();
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestThatWaitsAgain_IsRefused_WhenItsDeadlinePasses()
    {
        var time = new FakeTimeProvider();
        var lost = await StartWithALostMachineAsync(waiting: 1, failedMakings: int.MaxValue, time);
        await using var pool = lost.Pool;
        lost.MachineEnds.SetResult();
        await WaitsAgainAsync(lost);

        time.Advance(OneMachine.RequestTimeout);

        Assert.AreEqual(ExecutionOutcome.Refused, (await AnswerOfAsync(lost.Waiting[0])).Outcome);
        lost.Survivor.Release.SetResult();
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ARequestThatWaitsAgain_IsRefusedAsDisposed_WhenThePoolIsDisposed()
    {
        var lost = await StartWithALostMachineAsync(waiting: 1, failedMakings: int.MaxValue);
        var pool = lost.Pool;
        lost.MachineEnds.SetResult();
        await WaitsAgainAsync(lost);

        await pool.DisposeAsync();

        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => lost.Waiting[0].WaitAsync(Token));
        lost.Survivor.Release.SetResult();
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task RequestsThatWait_FailInTheOrderTheyArrived_WhenNoMachineIsLeft_AndNoneCanBeMade()
    {
        var ends = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var made = 0;
        using var failures = new SemaphoreSlim(0);
        var maker = new ScriptedProgram(() => new ScriptedMachine(async (_, _) =>
        {
            entered.SetResult();
            await ends.Task;
            return ResultOf(ExecutionOutcome.Interrupted);
        }))
        {
            // each making after the first fails when the test lets it, so that the order in which the requests fail is the test's to read.
            Making = async token =>
            {
                if (Interlocked.Increment(ref made) > 1)
                {
                    await failures.WaitAsync(token);
                    throw new InvalidOperationException("no session");
                }
            },
        };
        await using var pool = await StartAsync(maker, OneMachine);
        var first = InvokeAsync(pool);
        await entered.Task.WaitAsync(Token);
        var failed = Channel.CreateUnbounded<string>();
        var waiting = new[] { "A", "B", "C" }.Select(async name =>
        {
            try
            {
                await RequestAsync(pool, name);
            }
            catch (InvalidOperationException)
            {
                failed.Writer.TryWrite(name);
            }
        }).ToArray();

        ends.SetResult();
        failures.Release();
        foreach (var name in new[] { "A", "B", "C" })
        {
            failures.Release();
            Assert.AreEqual(name, await failed.Reader.ReadAsync(Token), "the request that waited longest fails first");
        }

        await Task.WhenAll(waiting).WaitAsync(Token);
        Assert.AreEqual(ExecutionOutcome.Interrupted, (await first).Outcome);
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
        await maker[0].AssertDisposedAsync("a recycled machine is disposed", Token);
        Assert.AreEqual(1, maker[0].Resets, "a machine is ended by a reset, and then disposed");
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
        await maker[0].AssertDisposedAsync("a recycled machine is disposed", Token);
        Assert.AreEqual(2, maker[0].Resets, "reset between its two requests, and once more as it ends");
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
        var replacing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stuck = new HeldMachine(stopsWhenCancelled: !abandoned);
        var makes = 0;
        var maker = new ScriptedProgram(() => Interlocked.Increment(ref makes) == 1 ? stuck.Machine : Answering(ProgramInvocationResult.Completed()))
        {
            Making = _ =>
            {
                if (Volatile.Read(ref makes) == 0)
                {
                    return Task.CompletedTask;
                }

                replacing.TrySetResult();
                return making.Task;
            },
        };
        var pool = await StartAsync(maker, OneMachine, time);
        var request = InvokeAsync(pool);
        await stuck.Entered.Reader.ReadAsync(Token);
        time.Advance(OneMachine.RequestTimeout + (abandoned ? OneMachine.StopTimeout : TimeSpan.Zero));
        await request;
        await replacing.Task.WaitAsync(Token);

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
        var started = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waits = false;
        var makes = 0;
        var maker = new ScriptedProgram(() =>
        {
            if (Interlocked.Increment(ref makes) == 2)
            {
                // the pool is disposed while it makes the machine that takes the first one's place.
                var disposing = pool!.DisposeAsync().AsTask();
                waits = !disposing.IsCompleted;
                started.SetResult(disposing);
            }

            return Answering(ProgramInvocationResult.Completed());
        });
        pool = await StartAsync(maker, OneMachine with { RecycleAfter = 1 });

        await InvokeAsync(pool);
        var disposing = await started.Task.WaitAsync(Token);
        await disposing.WaitAsync(Token);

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
    [DataRow("RequestTimeoutMax")]
    [DataRow("StopTimeoutMax")]
    [DataRow("ResetTimeoutMax")]
    [DataRow("RequestAndStopOverLongest")]
    [DataRow("ResetAndStopOverLongest")]
    public async Task APoolWithALimitThatIsOutOfRange_IsRefused(string limit)
    {
        var one = TimeSpan.FromMilliseconds(1);
        var options = limit switch
        {
            nameof(RDWebMachinePoolOptions.RecycleAfter) => OneMachine with { RecycleAfter = 0 },
            nameof(RDWebMachinePoolOptions.RequestTimeout) => OneMachine with { RequestTimeout = TimeSpan.Zero },
            nameof(RDWebMachinePoolOptions.StopTimeout) => OneMachine with { StopTimeout = TimeSpan.Zero },
            nameof(RDWebMachinePoolOptions.ResetTimeout) => OneMachine with { ResetTimeout = TimeSpan.Zero },
            "RequestTimeoutMax" => OneMachine with { RequestTimeout = TimeSpan.MaxValue },
            "StopTimeoutMax" => OneMachine with { StopTimeout = TimeSpan.MaxValue },
            "ResetTimeoutMax" => OneMachine with { ResetTimeout = TimeSpan.MaxValue },
            "RequestAndStopOverLongest" => OneMachine with { RequestTimeout = MachineDeadline.Longest, StopTimeout = one },
            _ => OneMachine with { ResetTimeout = MachineDeadline.Longest, StopTimeout = one },
        };

        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            StartAsync(new ScriptedProgram(() => Answering(ProgramInvocationResult.Completed())), options));
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task ATimeoutThatWithTheStopTimeoutIsTheLongestThatCounts_IsAccepted_AndARequestCompletes()
    {
        var time = new FakeTimeProvider();
        var options = OneMachine with { RequestTimeout = MachineDeadline.Longest - OneMachine.StopTimeout, ResetTimeout = MachineDeadline.Longest - OneMachine.StopTimeout };
        await using var pool = await StartAsync(new ScriptedProgram(() => Answering(ProgramInvocationResult.Completed())), options, time);

        var result = await InvokeAsync(pool);

        Assert.AreEqual(ExecutionOutcome.Completed, result.Outcome);
    }

    // the replacement is made on a thread of the pool's own: its making blocks the thread it runs on, which must not be the thread of the request whose
    // machine went, or of the clock that moved its deadline.
    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ARequestWhoseMachineGoes_IsAnsweredBeforeItsReplacementIsMade(bool abandoned)
    {
        var time = new FakeTimeProvider();
        var replacing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var held = new HeldMachine(stopsWhenCancelled: false);
        var calls = 0;
        var maker = new ScriptedProgram(() => abandoned ? held.Machine : Answering(ProgramInvocationResult.Completed()))
        {
            Making = _ =>
            {
                if (Interlocked.Increment(ref calls) == 2)
                {
                    replacing.SetResult();
                    release.Wait(Token);
                }

                return Task.CompletedTask;
            },
        };
        await using var pool = await StartAsync(maker, OneMachine with { RecycleAfter = 1 }, time);

        var request = Task.Run(() => pool.InvokeAsync(Invocation, Token), Token);
        Task advancing = Task.CompletedTask;
        if (abandoned)
        {
            await held.Entered.Reader.ReadAsync(Token);
            advancing = Task.Run(() => time.Advance(OneMachine.RequestTimeout + OneMachine.StopTimeout), Token);
        }

        try
        {
            await replacing.Task.WaitAsync(Token);
            var result = await AnswerOfAsync(request);
            Assert.AreEqual(abandoned ? ExecutionOutcome.Interrupted : ExecutionOutcome.Completed, result.Outcome);
        }
        finally
        {
            release.Set();
        }

        await advancing.WaitAsync(Token);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineThePoolRecycles_IsEndedByAResetWithADeadline_AndDisposedOnceItIsCut()
    {
        var time = new FakeTimeProvider();
        var terminate = new ResetThatWaits(stopsWhenCancelled: true);

        // only the first machine's reset waits: the one that replaces it is reset as the pool is disposed, on a clock that no longer moves.
        var made = 0;
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed())
        {
            Reset = Interlocked.Increment(ref made) == 1 ? terminate.ResetAsync : _ => Task.FromResult(true),
        });
        await using var pool = await StartAsync(maker, OneMachine with { RecycleAfter = 1 }, time);

        await InvokeAsync(pool);
        var token = await terminate.EnteredAsync(Token);

        Assert.IsFalse(token.IsCancellationRequested);
        Assert.IsFalse(maker[0].IsDisposed, "its Class_Terminate has not ended");
        time.Advance(OneMachine.ResetTimeout);
        await maker[0].AssertDisposedAsync("a reset cut short ends the machine", Token);
        Assert.IsTrue(token.IsCancellationRequested);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task DisposingThePool_EndsAnIdleMachineByAResetWithADeadline()
    {
        var time = new FakeTimeProvider();
        var terminate = new ResetThatWaits(stopsWhenCancelled: true);
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()) { Reset = terminate.ResetAsync });
        var pool = await StartAsync(maker, OneMachine, time);

        var disposing = pool.DisposeAsync().AsTask();
        var token = await terminate.EnteredAsync(Token);

        Assert.IsFalse(disposing.IsCompleted, "the machine is ending");
        time.Advance(OneMachine.ResetTimeout);
        await disposing.WaitAsync(Token);
        Assert.IsTrue(token.IsCancellationRequested);
        Assert.AreEqual(1, maker[0].Disposals);
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task DisposingThePool_EndsItsIdleMachinesTogether_InOneDeadline()
    {
        var time = new FakeTimeProvider();
        var terminate = new ResetThatWaits(stopsWhenCancelled: false);
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()) { Reset = terminate.ResetAsync });
        var pool = await StartAsync(maker, new RDWebMachinePoolOptions { MinMachines = 3, MaxMachines = 3 }, time);

        var disposing = pool.DisposeAsync().AsTask();
        await terminate.EnteredAsync(Token);
        time.Advance(OneMachine.ResetTimeout + OneMachine.StopTimeout);

        await disposing.WaitAsync(Token);
        Assert.IsTrue(maker.Made.All(machine => machine.Resets == 1), "every machine was reset at once, none after another's deadline");
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    public async Task AMachineWhoseEndingIgnoresItsToken_IsAbandonedAtTheDeadlines_AndDisposedOnceItEnds()
    {
        var time = new FakeTimeProvider();
        var terminate = new ResetThatWaits(stopsWhenCancelled: false);
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()) { Reset = terminate.ResetAsync });
        var pool = await StartAsync(maker, OneMachine, time);

        var disposing = pool.DisposeAsync().AsTask();
        await terminate.EnteredAsync(Token);
        time.Advance(OneMachine.ResetTimeout + OneMachine.StopTimeout);

        await disposing.WaitAsync(Token);
        Assert.IsFalse(maker[0].IsDisposed, "a machine that has not stopped is disposed only once it ends");
        terminate.Release.SetResult(true);
        await maker[0].AssertDisposedAsync("an abandoned machine is disposed once its reset ends", Token);
        Assert.AreEqual(1, maker[0].Disposals);
        Assert.AreEqual(1, maker[0].Resets, "an abandoned reset is not made twice");
    }

    [TestMethod]
    [Timeout(600_000, CooperativeCancellation = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DisposingThePool_DisposesAMachineWhoseResetFailsOrAnswersFalse(bool throws)
    {
        var maker = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed())
        {
            Reset = _ => throws ? throw new InvalidOperationException("the reset failed") : Task.FromResult(false),
        });
        var pool = await StartAsync(maker, OneMachine);

        await pool.DisposeAsync();

        Assert.AreEqual(1, maker[0].Disposals);
    }

    private static Task<ProgramInvocationResult> RequestAsync(RDWebMachinePool pool, string name, CancellationToken cancellationToken = default)
        => pool.InvokeAsync(Invocation with { Procedure = name }, cancellationToken);

    // a pool of one machine that goes when the test says (MachineEnds), and whose replacement cannot be made: it is parked in its making (Replacing), and
    // fails when the test says (MachineGoes), which returns once the pool has left the place, without awaiting, so that a test that holds the thread pool can
    // call it; any machine after that says which requests it served, in their order.
    private async Task<(RDWebMachinePool Pool, TaskCompletionSource MachineEnds, Action MachineGoes, Task Replacing)>
        StartWithAMachineThatGoesAsync(ConcurrentQueue<string> served)
    {
        var ends = new TaskCompletionSource();
        var goes = new ParkedMaking();
        var handled = new SemaphoreSlim(0);
        var makes = 0;
        var calls = 0;
        var pool = await StartAsync(new ScriptedProgram(() => Interlocked.Increment(ref makes) switch
        {
            1 => new ScriptedMachine(async (_, _) =>
            {
                await ends.Task;
                return ResultOf(ExecutionOutcome.Interrupted);
            }),
            2 => throw new InvalidOperationException("no session"),
            _ => new ScriptedMachine(invocation =>
            {
                served.Enqueue(invocation.Procedure);
                return ProgramInvocationResult.Completed();
            }),
        })
        {
            Making = async _ =>
            {
                if (Interlocked.Increment(ref calls) == 2)
                {
                    await goes;
                }
            },
        }, OneMachine);
        pool.FailedMakingHandled = () => handled.Release();
        return (pool, ends, () =>
        {
            goes.Resume();
            handled.Wait(Token);
        }, goes.Parked);
    }

    // a making that waits where the test can see it wait: Parked ends, and it is told on the channel it is given, once the making has awaited it. Resume lets
    // the making go on. The pool may deal with what follows on the caller's thread or on the one that was making, so a test that reads what the pool did
    // waits for the pool to say it is done (FailedMakingHandled), not for Resume to return.
    internal sealed class ParkedMaking(ChannelWriter<ParkedMaking>? told = null) : INotifyCompletion
    {
        private readonly TaskCompletionSource _parked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Action? _continuation;

        public Task Parked => _parked.Task;

        public bool IsCompleted => false;

        public ParkedMaking GetAwaiter() => this;

        public void GetResult()
        {
        }

        public void OnCompleted(Action continuation)
        {
            _continuation = continuation;
            told?.TryWrite(this);
            _parked.SetResult();
        }

        public void Resume() => _continuation!();
    }

    private static ProgramInvocationResult ResultOf(ExecutionOutcome outcome) => outcome switch
    {
        ExecutionOutcome.Completed => ProgramInvocationResult.Completed(),
        ExecutionOutcome.RuntimeError => ProgramInvocationResult.RuntimeError(11, "Division by zero", "VBR00011"),
        _ => ProgramInvocationResult.Ended(outcome, "It ended."),
    };
}
