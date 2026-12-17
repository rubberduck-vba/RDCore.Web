using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;

namespace RDCore.Web.Machines;

// what the pool and the kept machines do with their machines, and the work of theirs that their disposal waits for.
internal sealed class MachineWork(TimeSpan resetTimeout, TimeSpan stopTimeout, TimeProvider time)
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

    // a machine that throws as it is called is a machine whose reset threw.
    public static async Task<bool> ResetOnAsync(IProgramMachine machine, CancellationToken token)
        => await machine.ResetAsync(token).ConfigureAwait(false);

    // ends an abandoned machine once its work has ended. An abandoned invocation leaves the machine to end as any other does; an abandoned reset already
    // was that, and the machine is only disposed.
    public async Task EndOnceEndedAsync(IProgramMachine? machine, Task pending, bool reset)
    {
        try
        {
            await pending.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // how the abandoned machine's work ended does not matter: the machine goes either way.
        }

        if (reset)
        {
            await EndAsync(machine).ConfigureAwait(false);
        }
        else if (machine is not null)
        {
            await DisposeQuietlyAsync(machine).ConfigureAwait(false);
        }
    }

    // ends a machine: a reset lets go of what it holds, so that each object's Class_Terminate runs under a deadline, and then it is disposed, which finds
    // nothing left to let go of. A Class_Terminate that never ends would hold a disposal for good, since a disposal takes no token. A machine whose reset
    // does not stop within the deadlines is abandoned: it is disposed once the reset ends, if it ever does. There is nothing to end of a machine that was
    // never made, or that another took.
    public async Task EndAsync(IProgramMachine? machine)
    {
        if (machine is null)
        {
            return;
        }

        await using var deadline = new MachineDeadline(resetTimeout, stopTimeout, time, CancellationToken.None);
        var resetting = ResetOnAsync(machine, deadline.Token);
        if (!await deadline.EndsInTimeAsync(resetting).ConfigureAwait(false))
        {
            _ = EndOnceEndedAsync(machine, resetting, reset: false);
            return;
        }

        try
        {
            await resetting.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // a reset that fails or is cut short has wiped the session all the same, or the machine is disposed regardless.
        }

        await DisposeQuietlyAsync(machine).ConfigureAwait(false);
    }

    // a machine that fails as it is disposed is gone all the same: nothing of it is used again.
    private static async Task DisposeQuietlyAsync(IProgramMachine machine)
    {
        try
        {
            await machine.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }
}
