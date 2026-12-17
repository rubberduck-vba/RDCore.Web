namespace RDCore.Web.Tests;

// the thread pool with every thread taken, until it is disposed: what was queued to it meanwhile runs after what the test did meanwhile. The test awaits
// nothing while it holds it, and no other test runs.
internal sealed class HeldThreadPool : IDisposable
{
    private readonly ManualResetEvent _release = new(false);
    private readonly (int Workers, int Ports) _least;
    private readonly (int Workers, int Ports) _most;

    public HeldThreadPool()
    {
        ThreadPool.GetMinThreads(out _least.Workers, out _least.Ports);
        ThreadPool.GetMaxThreads(out _most.Workers, out _most.Ports);
        var threads = Math.Max(Environment.ProcessorCount, ThreadPool.ThreadCount);
        Assert.IsTrue(ThreadPool.SetMinThreads(threads, _least.Ports) && ThreadPool.SetMaxThreads(threads, _most.Ports));
        for (var thread = 0; thread < threads; thread++)
        {
            ThreadPool.UnsafeQueueUserWorkItem(_ => _release.WaitOne(), null);
        }

        while (Available > 0)
        {
            Thread.Sleep(1);
        }
    }

    private static int Available
    {
        get
        {
            ThreadPool.GetAvailableThreads(out var workers, out _);
            return workers;
        }
    }

    public void Dispose()
    {
        ThreadPool.SetMaxThreads(_most.Workers, _most.Ports);
        ThreadPool.SetMinThreads(_least.Workers, _least.Ports);
        _release.Set();
    }
}
