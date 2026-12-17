using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;

namespace RDCore.Web.Machines;

// what the pool and the kept machines do with their machines, and the work of theirs that their disposal waits for.
internal sealed class MachineWork
{
    private readonly Lock _gate = new();
    private int _running;
    private TaskCompletionSource? _ended;

    // the work counts from before it starts, so that what it does before it first waits, and the work it starts itself, are waited for too. A machine is
    // taken out of the pool or the registry inside the work, never before it: a disposal finds the machine there, or waits for the work that has it. Only
    // the machine of a request that still runs, and an abandoned one, are not waited for: they may never end.
    public void Start(Func<Task> work) => _ = RunAsync(work);

    // ends once no work runs.
    public Task WhenAllAsync()
    {
        lock (_gate)
        {
            return _running == 0 ? Task.CompletedTask : (_ended ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
    }

    private async Task RunAsync(Func<Task> work)
    {
        lock (_gate)
        {
            _running++;
        }

        try
        {
            await work().ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                if (--_running == 0)
                {
                    _ended?.SetResult();
                    _ended = null;
                }
            }
        }
    }

    // a machine that throws as it is called is a machine whose invocation threw.
    public static async Task<ProgramInvocationResult> InvokeOnAsync(IProgramMachine machine, ProgramInvocation invocation, CancellationToken token)
        => await machine.InvokeAsync(invocation, token).ConfigureAwait(false);

    public static async Task DisposeOnceEndedAsync(IProgramMachine? machine, Task pending)
    {
        try
        {
            await pending.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // how the abandoned machine's work ended does not matter: the machine goes either way.
        }

        await DisposeQuietlyAsync(machine).ConfigureAwait(false);
    }

    // a machine that fails as it is disposed is gone all the same: nothing of it is used again. There is nothing to dispose of a machine that was
    // never made, or that another took.
    public static async Task DisposeQuietlyAsync(IProgramMachine? machine)
    {
        if (machine is null)
        {
            return;
        }

        try
        {
            await machine.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }
}
