using Microsoft.AspNetCore.Builder;
using RDCore.Web.Host;
using RDCore.Web.Tests.Hosting;
using System.Net;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// A project outside RDCore.Web's library workspace that references RDWeb: the composition <c>rdc compose</c> wrote from
/// <c>Fixtures/RDWebOutside</c>, a workspace that lists the <c>library/RDWeb</c> folder RDCore.Web.Host ships, copied from the host's build output. The
/// test project's output has the folder as the host's has it, since the host's content is copied to the projects that reference it.
/// </summary>
[TestClass]
public sealed class RDWebOutsideProjectTests
{
    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source and the host's library/RDWeb folder.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebOutside.rdcomposition");

    private static readonly string Shipped = Path.Combine(AppContext.BaseDirectory, "library", "RDWeb");

    private static RDWebHostApplication s_host = null!;
    private static RunningApplication s_app = null!;

    public TestContext TestContext { get; set; } = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", Composition],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = "Production",
            },
            context.CancellationToken);
        s_host.Application.Urls.Add("http://127.0.0.1:0");
        s_app = await RunningApplication.StartAsync(s_host.Application, _ => { }, context.CancellationToken);
    }

    [ClassCleanup]
    public static async Task StopAsync()
    {
        await s_app.DisposeAsync();
        await s_host.DisposeAsync();
    }

    // the RDWeb modules the composition holds, each from the copy of the shipped folder that the outside workspace lists.
    private static string[] ComposedRDWebModules()
    {
        var composition = JsonNode.Parse(File.ReadAllText(Composition))!;
        return [.. composition["Definitions"]!.AsArray()
            .Select(definition => definition!["ModuleUri"]!.GetValue<string>())
            .Where(uri => uri.Split('#')[0].EndsWith("/RDWebOutside/RDWeb", StringComparison.Ordinal))
            .Select(uri => uri.Split('#')[1])
            .Distinct()
            .Order(StringComparer.Ordinal)];
    }

    [TestMethod]
    public void TheHostShipsTheRDWebFolder_WithEachModuleTheOutsideProjectWasComposedWith()
    {
        var composed = ComposedRDWebModules();
        Assert.IsTrue(composed.Contains("Results"), "the outside project was composed with the shipped folder's RDWeb");
        Assert.IsTrue(Directory.Exists(Shipped), $"{Shipped} is shipped");

        var shipped = Directory.EnumerateFiles(Shipped).Where(file => Path.GetExtension(file) is ".bas" or ".cls")
            .Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(composed, shipped);
        Assert.IsTrue(File.Exists(Path.Combine(Shipped, ".rdproj")), "the folder is a project a workspace lists");
    }

    [TestMethod]
    public async Task AnOutsideProjectsAction_ReturnsAStatusOfTheShippedLibrary()
    {
        using var response = await s_app.Client.GetAsync("api/stock/ducks", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.CancellationToken))!;
        Assert.AreEqual("No ducks in stock.", (string?)problem["detail"]);
    }

    [TestMethod]
    public async Task AnOutsideProjectsAction_ReturnsAnOkOfTheShippedLibrary()
    {
        using var response = await s_app.Client.GetAsync("api/stock/widgets", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(12, (int?)JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.CancellationToken)));
    }
}
