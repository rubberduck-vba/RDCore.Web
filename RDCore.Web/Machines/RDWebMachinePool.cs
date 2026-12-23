using Microsoft.Extensions.Logging;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using System.Threading.Channels;

namespace RDCore.Web.Machines;

/// <summary>
/// The machines of an RD-VBA program: each request borrows an idle one, runs on it alone, and returns it. A request that finds none idle waits for one,
/// without holding a thread.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The pool makes <see cref="RDWebMachinePoolOptions.MinMachines"/> machines when it starts, and more when a request finds none idle, up to
/// <see cref="RDWebMachinePoolOptions.MaxMachines"/>. A pool of one machine serves its requests one at a time, in the order they arrive.</item>
/// <item>After each request the pool resets the machine, then makes it idle. It recycles the machine (disposes it, and makes another) after
/// <see cref="RDWebMachinePoolOptions.RecycleAfter"/> requests, after an invocation that was interrupted, did not end, or threw, and after a reset that did
/// not complete.</item>
/// <item>A request that waits for a machine past <see cref="RDWebMachinePoolOptions.RequestTimeout"/> answers <see cref="ExecutionOutcome.Refused"/>. One
/// that runs past it is cancelled. A machine that has not stopped <see cref="RDWebMachinePoolOptions.StopTimeout"/> after its request's deadline, or after
/// its reset's, is abandoned: its request answers <see cref="ExecutionOutcome.Interrupted"/>, the pool makes another machine, and it disposes the abandoned
/// one if it ever ends.</item>
/// </list>
/// </remarks>
public sealed class RDWebMachinePool : IAsyncDisposable
{
    private readonly Func<CancellationToken, Task<IProgramMachine>> _create;
    private readonly RDWebMachinePoolOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger? _logger;

    // the idle machines, and a null for each vacant place, one that a machine left with no other in it: the request that reads it has the place.
    private readonly Channel<Pooled?> _idle = Channel.CreateUnbounded<Pooled?>();

    private readonly MachineWork _work;
    private readonly Lock _gate = new();
    private int _size;
    private int _vacant;
    private int _abandoned;
    private int _failed;
    private bool _disposed;

    private RDWebMachinePool(Func<CancellationToken, Task<IProgramMachine>> create, RDWebMachinePoolOptions options, TimeProvider time, ILogger? logger)
    {
        _logger = logger;
        _create = create;
        _options = options;
        _time = time;
        _work = new MachineWork(options.ResetTimeout, options.StopTimeout, time);
    }

    // a machine of the pool, and how many requests it served: only the request or the return that holds the machine reads or writes it.
    private sealed class Pooled(IProgramMachine machine)
    {
        public IProgramMachine Machine { get; } = machine;

        public int Served { get; set; }
    }

    /// <summary>
    /// How many machines the pool holds: idle, serving a request, or being made. An abandoned machine is not counted.
    /// </summary>
    public int Size
    {
        get
        {
            lock (_gate)
            {
                return _size;
            }
        }
    }

    /// <summary>
    /// How many machines the pool abandoned because they did not stop.
    /// </summary>
    public int Abandoned => Volatile.Read(ref _abandoned);

    /// <summary>
    /// How many times the pool, once started, could not make a machine, whether a request waited for it or not. A making whose request was aborted or passed
    /// its deadline before the making failed is not counted.
    /// </summary>
    public int Failed => Volatile.Read(ref _failed);

    // told once the pool has dealt with a making that failed (the place given up, or kept by a request that waits again), on the thread that dealt with it,
    // outside the gate. Only the tests set it: they read the size or move the clock after it, not after the failure, which the pool handles a moment later.
    internal Action? FailedMakingHandled { get; set; }

    /// <summary>
    /// Starts a pool: it makes its <see cref="RDWebMachinePoolOptions.MinMachines"/> machines, all of them idle.
    /// </summary>
    /// <param name="program">The program whose machines the pool makes, each a session of its own. The pool does not dispose it.</param>
    /// <param name="options">The pool's size and limits.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="timeProvider">The clock of the pool's deadlines; <see cref="TimeProvider.System"/> by default.</param>
    /// <param name="logger">Where the pool, once started, logs as an error a machine it could not make when no request gets that failure as its error; nothing is
    /// logged without it.</param>
    /// <returns>The pool, started.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="RDWebMachinePoolOptions.MaxMachines"/> is less than 1, <see cref="RDWebMachinePoolOptions.MinMachines"/> is negative or more than the
    /// maximum, <see cref="RDWebMachinePoolOptions.RecycleAfter"/> is less than 1, a timeout is not positive, or a timeout with the stop timeout is more than 49 days.
    /// </exception>
    public static async Task<RDWebMachinePool> StartAsync(IComposedProgram program, RDWebMachinePoolOptions options,
        CancellationToken cancellationToken, TimeProvider? timeProvider = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaxMachines < 1 || options.MinMachines < 0 || options.MinMachines > options.MaxMachines)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options, RDWebResources.Pool_InvalidSize);
        }

        if (options.RecycleAfter < 1 || !MachineDeadline.CanCount(options.RequestTimeout, options.StopTimeout)
            || !MachineDeadline.CanCount(options.ResetTimeout, options.StopTimeout))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options, RDWebResources.Pool_InvalidLimit);
        }

        var pool = new RDWebMachinePool(token => program.CreateMachineAsync(token).AsTask(), options, timeProvider ?? TimeProvider.System, logger);
        try
        {
            for (var made = 0; made < options.MinMachines; made++)
            {
                pool._size++;
                pool._idle.Writer.TryWrite(new Pooled(await program.CreateMachineAsync(cancellationToken).ConfigureAwait(false)));
            }
        }
        catch
        {
            await pool.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return pool;
    }

    /// <summary>
    /// Runs the invocation on an idle machine, once there is one, and returns the machine to the pool when it ends.
    /// </summary>
    /// <param name="invocation">The procedure, and its arguments.</param>
    /// <param name="cancellationToken">Cancels the wait for a machine, and the invocation: the request was aborted.</param>
    /// <returns>
    /// What the machine answered; <see cref="ExecutionOutcome.Refused"/> when no machine was idle before the request's deadline, and
    /// <see cref="ExecutionOutcome.Interrupted"/> when the machine did not stop after it.
    /// </returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled before a machine was idle.</exception>
    /// <exception cref="ObjectDisposedException">The pool is disposed.</exception>
    public async Task<ProgramInvocationResult> InvokeAsync(ProgramInvocation invocation, CancellationToken cancellationToken)
    {
        await using var deadline = new MachineDeadline(_options.RequestTimeout, _options.StopTimeout, _time, cancellationToken);
        Pooled pooled;
        try
        {
            pooled = await BorrowAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.Expired)
        {
            return ProgramInvocationResult.Ended(ExecutionOutcome.Refused, RDWebResources.Pool_NoMachineInTime);
        }

        var invoking = MachineWork.InvokeOnAsync(pooled.Machine, invocation, deadline.Token);
        if (!await deadline.EndsInTimeAsync(invoking).ConfigureAwait(false))
        {
            Abandon(pooled, invoking, reset: true);
            cancellationToken.ThrowIfCancellationRequested();
            return ProgramInvocationResult.Ended(ExecutionOutcome.Interrupted, RDWebResources.Pool_MachineDidNotStop);
        }

        ProgramInvocationResult result;
        try
        {
            result = await invoking.ConfigureAwait(false);
        }
        catch
        {
            _work.Start(() => RecycleAsync(pooled));
            throw;
        }

        // an outcome that leaves the session as a run leaves it; any other leaves it stopped part-way, and the machine goes.
        var reusable = result.Outcome is ExecutionOutcome.Completed or ExecutionOutcome.RuntimeError or ExecutionOutcome.Halted
            or ExecutionOutcome.NotFound;
        _work.Start(() => ReturnAsync(pooled, reusable));
        return result;
    }

    /// <summary>
    /// Disposes the pool: it takes no more requests, and disposes each machine, now when it is idle, or when it ends its request. The pool does not
    /// dispose the program: its owner does, once the pool is disposed.
    /// </summary>
    /// <returns>A task that completes when the idle machines and the pool's own work have ended.</returns>
    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _idle.Writer.TryComplete();
        }

        await _work.WhenAllAsync().ConfigureAwait(false);

        // together, so that stopping the host takes one deadline, not one for each machine.
        var ending = new List<Task>();
        while (_idle.Reader.TryRead(out var pooled))
        {
            ending.Add(_work.EndAsync(pooled?.Machine));
        }

        await Task.WhenAll(ending).ConfigureAwait(false);
    }

    private async Task<Pooled> BorrowAsync(CancellationToken cancellationToken)
    {
        bool waits;
        ValueTask<Pooled?> waiting = default;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            while (_idle.Reader.TryRead(out var idle))
            {
                if (idle is not null)
                {
                    return idle;
                }

                // nobody waits for the place, or it would have been handed over: the pool has it back.
                _vacant--;
            }

            waits = _size + _vacant >= _options.MaxMachines;
            if (waits)
            {
                // the wait starts under the gate, so that no place left after it goes to another request.
                waiting = _idle.Reader.ReadAsync(cancellationToken);
            }
            else
            {
                _size++;
            }
        }

        while (true)
        {
            if (waits)
            {
                try
                {
                    if (await waiting.ConfigureAwait(false) is { } returned)
                    {
                        return returned;
                    }
                }
                catch (ChannelClosedException)
                {
                    throw new ObjectDisposedException(GetType().FullName);
                }

                // the place is this request's: the pool counted it until now, so that no request that came later has it.
                lock (_gate)
                {
                    _vacant--;
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    _size++;
                }
            }

            try
            {
                return await MakeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                bool fails;
                lock (_gate)
                {
                    // a request that cannot make a machine waits again while the pool holds another one, which serves it or leaves a place; with none, it
                    // fails, and leaves its place to the request that waits next. A request that was cancelled waits no more.
                    fails = cancellationToken.IsCancellationRequested || _size <= 1;
                    if (fails)
                    {
                        LeavePlace();
                    }
                    else
                    {
                        _size--;
                        waiting = _idle.Reader.ReadAsync(cancellationToken);
                        waits = true;
                    }
                }

                // a request that waits again does not get the failure: the log is where it shows.
                if (!fails)
                {
                    _logger?.LogError(exception, RDWebResources.Pool_MachineNotMade);
                }

                FailedMakingHandled?.Invoke();
                if (fails)
                {
                    throw;
                }
            }
        }
    }

    // makes a machine for a place the pool counts already; the caller gives the place up when it cannot be made. A request cancelled as it was handed the
    // place makes none.
    private async Task<Pooled> MakeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return new Pooled(await _create(cancellationToken).ConfigureAwait(false));
        }
        catch when (!cancellationToken.IsCancellationRequested)
        {
            Interlocked.Increment(ref _failed);
            throw;
        }
    }

    // gives up a place the pool counted, for the next request that waits: it is written to the queue unless nobody can take it, and is then the pool's own,
    // for the next request that finds no machine idle. Under the gate.
    private void LeavePlace()
    {
        _size--;
        if (_idle.Writer.TryWrite(null))
        {
            _vacant++;
        }
    }

    private async Task ReturnAsync(Pooled pooled, bool reusable)
    {
        if (!reusable || ++pooled.Served >= _options.RecycleAfter)
        {
            await RecycleAsync(pooled).ConfigureAwait(false);
            return;
        }

        // the reset timeout cancels the reset; one that has not ended the stop timeout after that is abandoned with its machine.
        await using var deadline = new MachineDeadline(_options.ResetTimeout, _options.StopTimeout, _time, CancellationToken.None);
        var resetting = MachineWork.ResetOnAsync(pooled.Machine, deadline.Token);
        if (!await deadline.EndsInTimeAsync(resetting).ConfigureAwait(false))
        {
            Abandon(pooled, resetting, reset: false);
            return;
        }

        bool clean;
        try
        {
            clean = await resetting.ConfigureAwait(false);
        }
        catch (Exception)
        {
            clean = false;
        }

        if (!clean)
        {
            await RecycleAsync(pooled).ConfigureAwait(false);
        }
        else if (!TryIdle(pooled))
        {
            await _work.EndAsync(pooled.Machine).ConfigureAwait(false);
        }
    }

    private async Task RecycleAsync(Pooled pooled)
    {
        StartReplacing();
        await _work.EndAsync(pooled.Machine).ConfigureAwait(false);
    }

    // the abandoned machine is not waited for: it may never end. It is ended if it does: by a reset after an invocation, and only disposed after a reset.
    private void Abandon(Pooled pooled, Task pending, bool reset)
    {
        Interlocked.Increment(ref _abandoned);
        _ = _work.EndOnceEndedAsync(pooled.Machine, pending, reset);
        StartReplacing();
    }

    // the work starts on a thread of the pool's own: a machine takes 1 to 2 seconds to make, and the request whose machine went, which got here on its thread,
    // is answered before.
    private void StartReplacing() => _work.Start(() => Task.Run(ReplaceAsync));

    // the machine that takes the place of one that went: the pool's size is unchanged, unless it cannot be made.
    private async Task ReplaceAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                _size--;
                return;
            }
        }

        Pooled made;
        try
        {
            made = await MakeAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // a request that waits makes one in its place, or the next that finds none idle.
            lock (_gate)
            {
                LeavePlace();
            }

            _logger?.LogError(exception, RDWebResources.Pool_MachineNotMade);
            FailedMakingHandled?.Invoke();
            return;
        }

        if (!TryIdle(made))
        {
            await _work.EndAsync(made.Machine).ConfigureAwait(false);
        }
    }

    private bool TryIdle(Pooled pooled)
    {
        lock (_gate)
        {
            return !_disposed && _idle.Writer.TryWrite(pooled);
        }
    }
}
