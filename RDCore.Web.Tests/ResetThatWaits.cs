namespace RDCore.Web.Tests;

// the reset of a machine that the test holds: it says when it is entered, with the token it was given, and ends as the test's Release does. One that stops
// when cancelled throws as its token is cancelled; one that does not keeps holding.
internal sealed class ResetThatWaits(bool stopsWhenCancelled)
{
    public TaskCompletionSource<CancellationToken> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<bool> ResetAsync(CancellationToken token)
    {
        Entered.TrySetResult(token);
        return await (stopsWhenCancelled ? Release.Task.WaitAsync(token) : Release.Task).ConfigureAwait(false);
    }

    // the wait for the reset to be entered is bounded far beyond any entry, so that a reset never reached fails the test rather than hangs it.
    public async Task<CancellationToken> EnteredAsync(CancellationToken testToken)
    {
        Assert.AreSame(Entered.Task, await Task.WhenAny(Entered.Task, Task.Delay(TimeSpan.FromSeconds(30), testToken)), "the reset is never entered");
        return await Entered.Task;
    }
}
