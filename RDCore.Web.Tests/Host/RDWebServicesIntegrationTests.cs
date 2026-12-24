using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using RDCore.Runtime.Hosting;
using RDCore.SDK.Extensibility.Libraries;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using RDCore.Web.Machines;
using RDCore.Web.Runtime;
using RDCore.Web.Runtime.Http;
using RDCore.Web.Services;
using RDCore.Web.Tests.Hosting;
using System.Net;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The services of an RD-VBA program: the composition <c>rdc compose</c> wrote from <c>Samples/RDWebServices</c>, whose <c>Program.Run</c> registers a
/// price list, a request's notes and a calculator, which is given the two others. The calculator adds a note, and the controller sends the notes it was
/// given itself, so a response has the note only when both were given one object. An integration test, in the Slow category: it loads the composition's
/// file and makes machines of the program. It is served in memory, with no socket.
/// </summary>
[TestClass]
[TestCategory("Slow")]
public sealed class RDWebServicesIntegrationTests
{
    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebServices.rdcomposition");

    private const string Notes = "IQuoteNotes";

    // the quote of twelve ducks at 2.50, less 10%.
    private const string ADozenDucks = "duck/12";

    public TestContext TestContext { get; set; } = null!;

    private Task<RDWebHostApplication> HostAsync()
        => RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", Composition],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = "Production",
            },
            ComposedProgramFile.LoadAsync, TestContext.CancellationToken, configure: builder => builder.WebHost.UseTestServer());

    // Program.Run is all that says what the program's services are: without what it registers, the host refuses to start. The total takes the price list,
    // which only the calculator is given, and the note takes the calculator's notes to be the controller's.
    [TestMethod]
    public async Task AControllersCreate_IsGivenTheServicesProgramRunRegisters_EachMadeWithTheServicesItNeeds()
    {
        await using var host = await HostAsync();
        await host.Application.StartAsync(TestContext.CancellationToken);

        using var response = await host.Application.GetTestClient().GetAsync($"api/quotes/{ADozenDucks}", TestContext.CancellationToken);

        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, body);
        var quote = JsonNode.Parse(body)!;
        Assert.AreEqual("duck", (string?)quote["Item"]);
        Assert.AreEqual(27m, (decimal?)quote["Total"], "12 at the price list's 2.50, less the calculator's 10%");
        Assert.HasCount(1, quote["Notes"]!.AsArray(), "the note the calculator added, read by the controller: a scoped service is one object in a request");
    }

    [TestMethod]
    public async Task AnItemThePriceListDoesNotHave_IsNotFound()
    {
        await using var host = await HostAsync();
        await host.Application.StartAsync(TestContext.CancellationToken);

        using var response = await host.Application.GetTestClient().GetAsync("api/quotes/goose/12", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    // two requests, each of which adds one note, on one machine: the second response has two notes only when the second request was given the first one's
    // object. A machine of the pool is reset between them and a kept machine is not, so a kept one tells a scoped service from a singleton. The sample
    // registers its notes as Scoped: the singleton rows register them as AddSingleton does.
    [TestMethod]
    [DataRow("Scoped", false, 1, DisplayName = "scoped, on a machine of the pool: a new object")]
    [DataRow("Scoped", true, 1, DisplayName = "scoped, on a kept machine: a new object")]
    [DataRow("Singleton", false, 1, DisplayName = "singleton, on a machine of the pool: a new object")]
    [DataRow("Singleton", true, 2, DisplayName = "singleton, on a kept machine: the same object")]
    public async Task TheNextRequestOfAMachine_IsGivenTheSameObject_OnlyOfASingleton_OnAKeptMachine(string lifetime, bool kept, int expected)
    {
        var token = TestContext.CancellationToken;
        using var libraries = new RDWebLibraryFactory(new RDWebHttpOptions());
        var library = ProvidedLibraries.Reflect(typeof(RDWebHostApplication).Assembly).Single(provided => provided.Name == RDWebLibrary.Name);
        var options = new ComposedProgramOptions { ExtensionLibraries = [new LoadedExtensionLibrary("RDCore.Web", library, libraries)] };
        await using var program = new CountedProgram(await ComposedProgramFile.LoadAsync(Composition, options, token));

        var modules = RDWebProgramModules.Of(program);
        var recorded = await RDWebStartup.RunAsync(program, modules, new JsonObject(), token);
        Assert.AreEqual(RDWebServiceLifetime.Scoped, recorded.Services.Single(service => service.Name == Notes).Lifetime, "as Program.Run registers it");
        var configuration = recorded with
        {
            Services = [.. recorded.Services.Select(service
                => service.Name == Notes ? service with { Lifetime = Enum.Parse<RDWebServiceLifetime>(lifetime) } : service)],
        };
        var planner = RDWebDispatchPlanner.Create(modules, configuration, [], []);
        RDWebEndpoint[] endpoints = kept
            ? [Kept("new/{item}/{quantity}", makesMachine: true), Kept("{item}/{quantity}")]
            : [.. RDWebEndpointReader.Read(program)];
        var dispatches = new Dictionary<RDWebEndpoint, RDWebDispatch>(ReferenceEqualityComparer.Instance);
        foreach (var endpoint in endpoints)
        {
            dispatches[endpoint] = planner.PlanOf(endpoint);
        }

        await using var pool = await RDWebMachinePool.StartAsync(program, new() { MinMachines = 0, MaxMachines = 1 }, token);
        await using var keptMachines = new RDWebKeptMachines(program, new());
        await using var app = await InMemoryApplication.StartAsync(routes => routes.MapRDWebEndpoints(endpoints, pool, keptMachines, dispatches), token);
        var before = program.Made;

        var first = await app.GetAsync(kept ? $"kept/k1/new/{ADozenDucks}" : $"api/quotes/{ADozenDucks}", token);
        var second = await app.GetAsync(kept ? $"kept/k1/{ADozenDucks}" : $"api/quotes/{ADozenDucks}", token);

        TestContext.WriteLine($"ROW {lifetime}, kept {kept}, machines {program.Made - before}: "
            + $"{(int)first.Status} {first.Body}, then {(int)second.Status} {second.Body}");
        Assert.AreEqual(1, NotesOf(first), "the first request's own note");
        Assert.AreEqual(expected, NotesOf(second));
        Assert.AreEqual(1, program.Made - before, "one machine served both requests");

        // the sample's action, on the kept machine whose key the route gives.
        static RDWebEndpoint Kept(string route, bool makesMachine = false)
            => RDWebEndpoint.FromAnnotation("QuotesController", "kept/{key}", "GetQuote", ["item", "quantity"], RDWebAnnotations.HttpGet, route,
                keptMachineKey: "key", makesMachine: makesMachine)!;

        static int NotesOf((HttpStatusCode Status, string Body) answer)
        {
            Assert.AreEqual(HttpStatusCode.OK, answer.Status, answer.Body);
            return JsonNode.Parse(answer.Body)!["Notes"]!.AsArray().Count;
        }
    }
}
