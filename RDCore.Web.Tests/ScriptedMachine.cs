using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using System.Collections.Concurrent;

namespace RDCore.Web.Tests;

// a machine whose answers the test writes: what a session of an RD-VBA program would answer, without the program. It keeps each invocation it was given,
// counts its resets (clean unless the test's Reset says otherwise), and says when it is disposed, how many
// times, and whether an invocation was running then. A machine whose FailsAsItIsDisposed is set throws once it has said so.
internal sealed class ScriptedMachine(Func<ProgramInvocation, CancellationToken, Task<ProgramInvocationResult>> answer) : IProgramMachine
{
    private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _resets;
    private int _disposals;
    private volatile Task? _running;

    public ScriptedMachine(Func<ProgramInvocation, ProgramInvocationResult> answer)
        : this((invocation, _) => Task.FromResult(answer(invocation)))
    {
    }

    public ConcurrentQueue<ProgramInvocation> Invocations { get; } = new();

    public Func<CancellationToken, Task<bool>> Reset { get; init; } = _ => Task.FromResult(true);

    public int Resets => Volatile.Read(ref _resets);

    public bool IsDisposed => _disposed.Task.IsCompleted;

    public int Disposals => Volatile.Read(ref _disposals);

    public bool WasDisposedWhileItRan { get; private set; }

    public bool FailsAsItIsDisposed { get; init; }

    public Task Disposed => _disposed.Task;

    // the wait for a disposal is bounded far beyond any disposal, so that a machine never disposed fails the test, with its message, rather than hangs it.
    public async Task AssertDisposedAsync(string message, CancellationToken cancellationToken)
    {
        var first = await Task.WhenAny(Disposed, Task.Delay(TimeSpan.FromSeconds(30), cancellationToken)).ConfigureAwait(false);
        Assert.AreSame(Disposed, first, message);
    }

    public Task<ProgramInvocationResult> InvokeAsync(ProgramInvocation invocation, CancellationToken cancellationToken)
    {
        Invocations.Enqueue(invocation);
        var running = answer(invocation, cancellationToken);
        _running = running;
        return running;
    }

    public Task<bool> ResetAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _resets);
        return Reset(cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        WasDisposedWhileItRan |= _running is { IsCompleted: false };
        Interlocked.Increment(ref _disposals);
        _disposed.TrySetResult();
        return FailsAsItIsDisposed ? throw new InvalidOperationException("the session failed as it ended") : ValueTask.CompletedTask;
    }
}
