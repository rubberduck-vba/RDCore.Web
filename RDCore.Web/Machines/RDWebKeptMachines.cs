using Microsoft.Extensions.Logging;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;

namespace RDCore.Web.Machines;

/// <summary>
/// The machines of an RD-VBA program that are kept between requests, each for a key: a request with that key runs on that machine, which is never reset,
/// so its module-level variables, its objects and the rest of its state are what the requests before it left.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A request that makes a machine makes it for its key, then runs on it; one whose key has a machine already is not run. Any other request runs on
/// the machine of its key, once its machine is free: one invocation at a time per machine, in the order they arrive. A request waits without holding a
/// thread.</item>
/// <item>A request that ends with <see cref="ExecutionOutcome.Completed"/>, <see cref="ExecutionOutcome.RuntimeError"/> or
/// <see cref="ExecutionOutcome.NotFound"/> leaves its machine kept, unless the request ended the program
/// (<see cref="ProgramInvocationResult.EndedProgram"/>), as a run-time error that nothing handles does. A program that ended, any other outcome, an
/// invocation that throws, and a machine that is abandoned end the machine: it is disposed, and its key has no machine afterwards. So does a request that
/// made its machine and was refused for an argument (<see cref="ProgramInvocationResult.RefusedArgument"/>): it can be sent again with another value. The
/// request is answered as its machine answered it.</item>
/// <item>A machine that has had no request for <see cref="RDWebKeptMachinesOptions.IdleTimeout"/> is disposed.</item>
/// <item>A request that waits for its machine past <see cref="RDWebKeptMachinesOptions.RequestTimeout"/> answers <see cref="ExecutionOutcome.Refused"/>.
/// One that runs past it is cancelled, and a machine that has not stopped <see cref="RDWebKeptMachinesOptions.StopTimeout"/> later is abandoned: its
/// request answers <see cref="ExecutionOutcome.Interrupted"/>, and the machine is disposed if it ever ends.</item>
/// </list>
/// </remarks>
public sealed class RDWebKeptMachines : IAsyncDisposable
{
    private readonly IComposedProgram _program;
    private readonly RDWebKeptMachinesOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger? _logger;
    private int _toldThatEndedProgramIsNotSaid;
    private readonly Dictionary<string, Kept> _kept = new(StringComparer.Ordinal);
    private readonly MachineWork _work;
    private readonly Lock _gate = new();
    private bool _disposed;

    /// <summary>
    /// Makes the registry of the kept machines of a program, with no machine kept.
    /// </summary>
    /// <param name="program">The program whose machines are kept, each a session of its own. The registry does not dispose it.</param>
    /// <param name="options">The registry's limits.</param>
    /// <param name="timeProvider">The clock of the deadlines; <see cref="TimeProvider.System"/> by default.</param>
    /// <param name="logger">
    /// Where the registry logs one warning when a machine answers a run-time error without saying whether it ended the program; nowhere by default.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="RDWebKeptMachinesOptions.MaxMachines"/> is less than 1, a timeout is not positive, or a timeout (the request's with the stop timeout) is more than 49 days.
    /// </exception>
    public RDWebKeptMachines(IComposedProgram program, RDWebKeptMachinesOptions options, TimeProvider? timeProvider = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaxMachines < 1 || options.IdleTimeout <= TimeSpan.Zero || options.IdleTimeout > MachineDeadline.Longest
            || !MachineDeadline.CanCount(options.RequestTimeout, options.StopTimeout) || !MachineDeadline.CanCount(options.ResetTimeout, options.StopTimeout))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options, RDWebResources.KeptMachines_InvalidLimit);
        }

        _program = program;
        _options = options;
        _time = timeProvider ?? TimeProvider.System;
        _logger = logger;
        _work = new MachineWork(options.ResetTimeout, options.StopTimeout, _time);
    }

    // a kept machine: its key, the machine once it is made, and the turn that one request at a time holds. Gone is set, under the registry's gate, when the
    // machine leaves the registry; a request that then gets the turn finds no machine. Uses counts the requests the machine has served: an idle
    // deadline follows one of them, and ends the machine only while that one is the last.
    private sealed class Kept(string key, bool taken)
    {
        public string Key { get; } = key;

        public IProgramMachine? Machine { get; set; }

        public SemaphoreSlim Turn { get; } = new(taken ? 0 : 1, 1);

        public ITimer? Idle { get; set; }

        public int Uses { get; set; }

        public bool Gone { get; set; }
    }

    /// <summary>
    /// How many machines are kept: made, or being made.
    /// </summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _kept.Count;
            }
        }
    }

    /// <summary>
    /// Runs the invocation on the machine kept for the key, once it is free; a request that makes a machine makes it first.
    /// </summary>
    /// <param name="key">The key of the machine, as the request names it.</param>
    /// <param name="invocation">The procedure, and its arguments.</param>
    /// <param name="makesMachine">Whether the request makes the machine of its key.</param>
    /// <param name="cancellationToken">Cancels the wait for the machine, and the invocation: the request was aborted.</param>
    /// <returns>
    /// <see cref="RDWebKeptMachineStatus.Served"/> with what the machine answered: <see cref="ExecutionOutcome.Refused"/> when the machine was not free before
    /// the request's deadline, and <see cref="ExecutionOutcome.Interrupted"/> when it did not stop after it. Otherwise why the request reached no machine.
    /// </returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled before the machine was free.</exception>
    /// <exception cref="ObjectDisposedException">The registry is disposed.</exception>
    public async Task<RDWebKeptMachineAnswer> InvokeAsync(string key, ProgramInvocation invocation, bool makesMachine, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);

        await using var deadline = new MachineDeadline(_options.RequestTimeout, _options.StopTimeout, _time, cancellationToken);
        Kept? kept;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (makesMachine)
            {
                if (_kept.ContainsKey(key))
                {
                    return new RDWebKeptMachineAnswer(RDWebKeptMachineStatus.AlreadyMade);
                }

                if (_kept.Count >= _options.MaxMachines)
                {
                    return new RDWebKeptMachineAnswer(RDWebKeptMachineStatus.Full);
                }

                // the request that makes the machine holds its turn from the start: a request for the same key waits until it is made.
                kept = new Kept(key, taken: true);
                _kept.Add(key, kept);
            }
            else if (!_kept.TryGetValue(key, out kept))
            {
                return new RDWebKeptMachineAnswer(RDWebKeptMachineStatus.NoMachine);
            }
        }

        var holds = makesMachine;
        try
        {
            if (makesMachine)
            {
                try
                {
                    kept.Machine = await _program.CreateMachineAsync(deadline.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (deadline.Expired)
                {
                    Take(kept);
                    return Served(ProgramInvocationResult.Ended(ExecutionOutcome.Refused, RDWebResources.Pool_NoMachineInTime));
                }
                catch
                {
                    Take(kept);
                    throw;
                }
            }
            else
            {
                try
                {
                    await kept.Turn.WaitAsync(deadline.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (deadline.Expired)
                {
                    return Served(ProgramInvocationResult.Ended(ExecutionOutcome.Refused, RDWebResources.Pool_NoMachineInTime));
                }

                holds = true;
                if (IsGone(kept))
                {
                    return new RDWebKeptMachineAnswer(RDWebKeptMachineStatus.NoMachine);
                }

                kept.Idle?.Dispose();
            }

            var invoking = MachineWork.InvokeOnAsync(kept.Machine!, invocation, deadline.Token);
            if (!await deadline.EndsInTimeAsync(invoking).ConfigureAwait(false))
            {
                _ = _work.EndOnceEndedAsync(Take(kept), invoking, reset: true);
                cancellationToken.ThrowIfCancellationRequested();
                return Served(ProgramInvocationResult.Ended(ExecutionOutcome.Interrupted, RDWebResources.Pool_MachineDidNotStop));
            }

            ProgramInvocationResult result;
            try
            {
                result = await invoking.ConfigureAwait(false);
            }
            catch
            {
                End(kept);
                throw;
            }

            // an outcome that leaves the session as a run leaves it keeps the machine, unless the program ended with it; any other leaves it stopped
            // part-way, or ended, and the machine goes. So does the machine of the request that made it, when an argument of it was refused: the procedure
            // did not run, and the key is left free for the request to be sent again.
            if (result.EndedProgram == true
                || makesMachine && result.RefusedArgument is not null
                || result.Outcome is not (ExecutionOutcome.Completed or ExecutionOutcome.RuntimeError or ExecutionOutcome.NotFound))
            {
                End(kept);
            }
            else if (result.Outcome is ExecutionOutcome.RuntimeError && result.EndedProgram is null
                && Interlocked.Exchange(ref _toldThatEndedProgramIsNotSaid, 1) == 0)
            {
                // a runtime that does not say: the machine is kept, as ending it would lose a program to an argument that is only refused.
                _logger?.LogWarning(RDWebResources.KeptMachines_EndedProgramNotSaid);
            }

            return Served(result);
        }
        finally
        {
            if (holds)
            {
                if (!IsGone(kept))
                {
                    var uses = ++kept.Uses;
                    kept.Idle = _time.CreateTimer(_ => _work.Start(() => EndIdleAsync(kept, uses)), null, _options.IdleTimeout, Timeout.InfiniteTimeSpan);
                }

                kept.Turn.Release();
            }
        }
    }

    /// <summary>
    /// Disposes the registry: it takes no more requests, and disposes each machine, now when it is free, or when its request ends. The registry does not
    /// dispose the program: its owner does, once the registry is disposed.
    /// </summary>
    /// <returns>A task that completes when the free machines and the registry's own work have ended.</returns>
    public async ValueTask DisposeAsync()
    {
        Kept[] all;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            all = [.. _kept.Values];
            _kept.Clear();
            foreach (var kept in all)
            {
                kept.Gone = true;
            }
        }

        // the free machines end together, so that stopping the host takes one deadline, not one for each machine.
        var ending = new List<Task>();
        foreach (var kept in all)
        {
            if (await kept.Turn.WaitAsync(0).ConfigureAwait(false))
            {
                var machine = Take(kept);
                kept.Turn.Release();
                ending.Add(_work.EndAsync(machine));
            }
            else
            {
                // a request holds the machine: it is ended once that request lets go of it, and the registry does not wait for that.
                _ = EndWhenFreeAsync(kept);
            }
        }

        await Task.WhenAll(ending).ConfigureAwait(false);
        await _work.WhenAllAsync().ConfigureAwait(false);
    }

    private static RDWebKeptMachineAnswer Served(ProgramInvocationResult result) => new(RDWebKeptMachineStatus.Served, result);

    private bool IsGone(Kept kept)
    {
        lock (_gate)
        {
            return kept.Gone;
        }
    }

    private void End(Kept kept) => _work.Start(() => _work.EndAsync(Take(kept)));

    // takes the machine out of the registry, for the one that holds its turn to dispose: whoever takes it next finds none. There is none either when it
    // was never made.
    private IProgramMachine? Take(Kept kept)
    {
        lock (_gate)
        {
            kept.Gone = true;
            if (_kept.TryGetValue(kept.Key, out var current) && ReferenceEquals(current, kept))
            {
                _kept.Remove(kept.Key);
            }
        }

        kept.Idle?.Dispose();
        var machine = kept.Machine;
        kept.Machine = null;
        return machine;
    }

    // the idle deadline of a machine that no request holds, which each request restarts when it ends. One that passed before the machine's last request
    // may be handled after it, and ends nothing.
    private async Task EndIdleAsync(Kept kept, int uses)
    {
        if (!await kept.Turn.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        var machine = kept.Uses == uses ? Take(kept) : null;
        kept.Turn.Release();
        await _work.EndAsync(machine).ConfigureAwait(false);
    }

    private async Task EndWhenFreeAsync(Kept kept)
    {
        await kept.Turn.WaitAsync().ConfigureAwait(false);
        var machine = Take(kept);
        kept.Turn.Release();
        await _work.EndAsync(machine).ConfigureAwait(false);
    }
}
