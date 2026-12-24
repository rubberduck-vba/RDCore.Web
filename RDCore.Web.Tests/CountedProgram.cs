using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Workspace;

namespace RDCore.Web.Tests;

// a real program, and how many machines it made.
internal sealed class CountedProgram(IComposedProgram program) : IComposedProgram
{
    private int _made;

    public int Made => Volatile.Read(ref _made);

    public IReadOnlyList<RDCoreDocument> Documents => program.Documents;

    public ValueTask<IProgramMachine> CreateMachineAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _made);
        return program.CreateMachineAsync(cancellationToken);
    }

    public ValueTask DisposeAsync() => program.DisposeAsync();
}
