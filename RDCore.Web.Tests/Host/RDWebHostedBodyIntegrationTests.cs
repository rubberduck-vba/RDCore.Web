using RDCore.Runtime.Hosting;
using RDCore.SDK.Extensibility.Libraries;
using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Workspace;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using RDCore.Web.Machines;
using RDCore.Web.Runtime;
using RDCore.Web.Runtime.Http;
using RDCore.Web.Tests.Hosting;
using System.Net;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The JSON bodies of requests to an RD-VBA program: the composition <c>rdc compose</c> wrote from <c>Samples/RDWebHosted</c>, its actions run on a
/// machine of the pool and on a kept one. An integration test, in the Slow category: it loads the composition's file and makes machines of the program.
/// </summary>
[TestClass]
[TestCategory("Slow")]
public sealed class RDWebHostedBodyIntegrationTests
{
    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebHosted.rdcomposition");

    // the program, and how many machines it made.
    private sealed class CountedProgram(IComposedProgram program) : IComposedProgram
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

    public TestContext TestContext { get; set; } = null!;

    // a pool's endpoint, or a kept machine's, whose key the route gives.
    private static RDWebEndpoint Endpoint(string procedure, string body, string[] parameters, bool kept = false, bool makesMachine = false)
        => RDWebEndpoint.FromAnnotation("OrdersController", kept ? "kept/{key}" : "pooled", procedure, parameters, RDWebAnnotations.HttpPost,
            makesMachine ? "new" : procedure, body, kept ? "key" : null, makesMachine)!;

    // a class, a String and a Long: the types the program's actions declare for the parameter the body binds.
    [TestMethod]
    [DataRow("pooled, a class, a key given twice", "pooled/AddLine?id=7", "{\"Item\":\"duck\",\"Item\":\"goose\"}", "{\"Item\":\"duck\"}")]
    [DataRow("pooled, a class, a lone surrogate in a value", "pooled/AddLine?id=7", "{\"Item\":\"\\ud800\"}", "{\"Item\":\"duck\"}")]
    [DataRow("pooled, a class, a lone surrogate in a key", "pooled/AddLine?id=7", "{\"\\ud800\":1}", "{\"Item\":\"duck\"}")]
    [DataRow("pooled, a class, a value that is not UTF-8", "pooled/AddLine?id=7", "{\"Item\":\"\u00ff\"}", "{\"Item\":\"duck\"}")]
    [DataRow("kept, a class, a key given twice", "kept/k1/AddLine?id=7", "{\"Item\":\"duck\",\"Item\":\"goose\"}", "{\"Item\":\"duck\"}")]
    [DataRow("kept, a String, a lone surrogate", "kept/k1/RemoveOrder?id=7", "\"\\ud800\"", "\"late\"")]
    [DataRow("kept, a Long, a lone surrogate", "kept/k1/GetOrder", "\"\\ud800\"", "7")]
    public async Task ABodyThatCannotBeReadWhole_AnswersBadRequest_AndRunsNothing(string what, string path, string json, string good)
    {
        var token = TestContext.CancellationToken;
        using var libraries = new RDWebLibraryFactory(new RDWebHttpOptions());
        var library = ProvidedLibraries.Reflect(typeof(RDWebHostApplication).Assembly).Single(provided => provided.Name == RDWebLibrary.Name);
        var options = new ComposedProgramOptions { ExtensionLibraries = [new LoadedExtensionLibrary("RDCore.Web", library, libraries)] };
        await using var program = new CountedProgram(await ComposedProgramFile.LoadAsync(Composition, options, token));
        await using var pool = await RDWebMachinePool.StartAsync(program, new() { MinMachines = 0, MaxMachines = 1 }, token);
        await using var kept = new RDWebKeptMachines(program, new());
        RDWebEndpoint[] endpoints =
        [
            Endpoint("AddLine", "line", ["id", "line"]), Endpoint("GetOrder", "id", ["id"], kept: true, makesMachine: true),
            Endpoint("AddLine", "line", ["id", "line"], kept: true), Endpoint("GetOrder", "id", ["id"], kept: true),
            Endpoint("RemoveOrder", "reason", ["id", "reason"], kept: true),
        ];
        await using var app = await InMemoryApplication.StartAsync(routes => routes.MapRDWebEndpoints(endpoints, pool, kept), token);

        // the one machine the row's requests run on.
        var (first, answer) = path.StartsWith("kept", StringComparison.Ordinal)
            ? await app.PostAsync("kept/k1/new", "7", token) : await app.PostAsync(path, good, token);
        Assert.AreEqual(HttpStatusCode.OK, first, answer);

        var refused = await app.PostAsync(path, json, token);
        var next = await app.PostAsync(path, good, token);

        TestContext.WriteLine($"ROW real, {what}: {(int)refused.Status}, next {(int)next.Status}, machines {program.Made}, {refused.Body}");
        Assert.AreEqual(HttpStatusCode.BadRequest, refused.Status, refused.Body);
        Assert.AreEqual(HttpStatusCode.OK, next.Status, next.Body);
        Assert.AreEqual(1, program.Made);
    }
}
