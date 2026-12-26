using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Workspace;
using System.Collections.Concurrent;

namespace RDCore.Web.Tests;

// a program of the test's documents, none unless it gives some, whose machines the test makes: the machines it made, in the order it made them. Each
// machine is made at once, or once what Making gives has ended. Its JSON schemas are the test's (Schemas), with the prefix each call asks for.
internal sealed class ScriptedProgram(Func<ScriptedMachine> make, IReadOnlyList<RDCoreDocument>? documents = null) : IComposedProgram
{
    public Func<string, ProgramJsonSchemas?>? Schemas { get; init; }

    public Func<CancellationToken, Task>? Making { get; init; }

    public ValueTask<ProgramJsonSchemas?> JsonSchemasAsync(string referencePrefix, CancellationToken cancellationToken)
        => ValueTask.FromResult(Schemas?.Invoke(referencePrefix));

    public ConcurrentQueue<ScriptedMachine> Made { get; } = new();

    public ScriptedMachine this[int index] => Made.ElementAt(index);

    public IReadOnlyList<RDCoreDocument> Documents { get; } = documents ?? [];

    public async ValueTask<IProgramMachine> CreateMachineAsync(CancellationToken cancellationToken)
    {
        if (Making is { } making)
        {
            await making(cancellationToken);
        }

        var machine = make();
        Made.Enqueue(machine);
        return machine;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
