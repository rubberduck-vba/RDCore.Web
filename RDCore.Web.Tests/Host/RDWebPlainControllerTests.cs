using Microsoft.AspNetCore.Builder;
using RDCore.Web.Host;
using RDCore.Web.Tests.Hosting;
using System.Net;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// A result an action returns, in a program that has nothing else the dispatch needs: the composition <c>rdc compose</c> wrote from
/// <c>library/RDWebPlain</c>, whose only controller, <c>StatusController</c>, is a class with no default instance, and which has no <c>Program.Run</c>, no
/// service and no action given the request's context.
/// </summary>
[TestClass]
public sealed class RDWebPlainControllerTests
{
    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebPlain.rdcomposition");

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

    [TestMethod]
    public async Task AnErrorStatusAnActionReturns_IsItsStatus_WithItsMessageAsTheProblemDetailsDetail()
    {
        using var response = await s_app.Client.GetAsync("api/status/database", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.CancellationToken))!.AsObject();
        Assert.AreEqual(503, (int?)problem["status"]);
        Assert.AreEqual("The database is down.", (string?)problem["detail"]);
    }

    [TestMethod]
    public async Task AnyOtherStatusAnActionReturns_IsItsStatus_WithItsMessageAsTheBody()
    {
        using var response = await s_app.Client.GetAsync("api/status/cache", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("cache is up.", (string?)JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.CancellationToken)));
    }
}
