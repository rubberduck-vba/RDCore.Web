namespace RDCore.Web.Machines;

// the deadlines of a request, or of a reset, all set when it arrives so that each one runs from then, its wait for a machine included: the timeout
// cancels its token, and work that has not ended the stop timeout after that is abandoned.
internal sealed class MachineDeadline : IAsyncDisposable
{
    private readonly CancellationToken _aborted;
    private readonly CancellationTokenSource _deadline;
    private readonly CancellationTokenSource _token;
    private readonly CancellationTokenSource _answered = new();
    private readonly Task _abandonment;

    // the longest a timer, a delay or a cancellation source counts: a millisecond more throws.
    public static readonly TimeSpan Longest = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // whether the deadlines of a timeout and a stop timeout can be counted: both are over zero, and the two together are at most Longest, since the
    // abandonment counts them in one delay. Written so that nothing overflows.
    public static bool CanCount(TimeSpan timeout, TimeSpan stopTimeout)
        => timeout > TimeSpan.Zero && stopTimeout > TimeSpan.Zero && timeout <= Longest && stopTimeout <= Longest - timeout;

    public MachineDeadline(TimeSpan timeout, TimeSpan stopTimeout, TimeProvider time, CancellationToken aborted)
    {
        _aborted = aborted;
        _deadline = new CancellationTokenSource(timeout, time);
        _token = CancellationTokenSource.CreateLinkedTokenSource(aborted, _deadline.Token);
        _abandonment = Task.Delay(timeout + stopTimeout, time, _answered.Token);
    }

    // cancelled at the deadline, or when the request is aborted.
    public CancellationToken Token => _token.Token;

    // the deadline passed and the request was not aborted: a wait for a machine that ends so is refused.
    public bool Expired => _deadline.IsCancellationRequested && !_aborted.IsCancellationRequested;

    // whether the work ended before it was abandoned.
    public async Task<bool> EndsInTimeAsync(Task work) => await Task.WhenAny(work, _abandonment).ConfigureAwait(false) == work;

    public async ValueTask DisposeAsync()
    {
        await _answered.CancelAsync().ConfigureAwait(false);
        _answered.Dispose();
        _token.Dispose();
        _deadline.Dispose();
    }
}
