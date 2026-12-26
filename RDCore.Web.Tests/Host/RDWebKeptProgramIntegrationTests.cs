using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RDCore.Runtime.Hosting;
using RDCore.Web.Host;
using System.Net;
using System.Security.Claims;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// A real kept program: the composition <c>rdc compose</c> wrote from <c>Samples/RDWebKept</c>, whose only controller keeps a score for each game. An
/// integration test, in the Slow category: it loads the composition's file and makes machines of the program. It is served in memory, with no socket.
/// </summary>
[TestClass]
[TestCategory("Slow")]
public sealed class RDWebKeptProgramIntegrationTests
{
    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebKept.rdcomposition");

    // the request header whose value is the name of the user the request is signed in as.
    private const string SignedInAs = "X-Test-User";

    public TestContext TestContext { get; set; } = null!;

    private sealed class SignsInByHeader : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                if (context.Request.Headers.TryGetValue(SignedInAs, out var name))
                {
                    context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, name.ToString())], "test"));
                }

                return following(context);
            });
            next(app);
        };
    }

    private async Task<RDWebHostApplication> StartedAsync()
    {
        var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", Composition],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = "Production",
            },
            ComposedProgramFile.LoadAsync, TestContext.CancellationToken, configure: builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton<IStartupFilter>(new SignsInByHeader());
            });
        await host.Application.StartAsync(TestContext.CancellationToken);
        return host;
    }

    private async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpClient client, HttpMethod method, string path, string user = "Ada")
    {
        using var request = new HttpRequestMessage(method, $"api/games/g1/{path}");
        request.Headers.Add(SignedInAs, user);
        using var response = await client.SendAsync(request, TestContext.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);
        TestContext.WriteLine($"ROW {user} {method} {path}: {(int)response.StatusCode} {body}");
        return (response.StatusCode, body);
    }

    [TestMethod]
    public async Task AnErrorNothingHandlesEndsTheProgram_AndARefusedArgumentKeepsIt()
    {
        await using var host = await StartedAsync();
        var client = host.Application.GetTestClient();
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(client, HttpMethod.Post, "new")).Status);
        Assert.AreEqual("3", (await SendAsync(client, HttpMethod.Post, "add/3")).Body);

        var refused = await SendAsync(client, HttpMethod.Post, "add/abc");
        var kept = await SendAsync(client, HttpMethod.Post, "add/4");

        Assert.AreEqual(HttpStatusCode.BadRequest, refused.Status, refused.Body);
        Assert.Contains("'points'", (string?)JsonNode.Parse(refused.Body)!["detail"] ?? string.Empty, refused.Body);
        Assert.AreEqual("7", kept.Body, "a refused argument keeps the program and its score");

        var failed = await SendAsync(client, HttpMethod.Post, "fail");
        var after = await SendAsync(client, HttpMethod.Post, "add/1");
        var again = await SendAsync(client, HttpMethod.Post, "new");

        Assert.AreEqual(HttpStatusCode.InternalServerError, failed.Status, failed.Body);
        Assert.AreEqual(HttpStatusCode.NotFound, after.Status, after.Body);
        Assert.AreEqual(HttpStatusCode.NoContent, again.Status, again.Body);
        Assert.AreEqual("1", (await SendAsync(client, HttpMethod.Post, "add/1")).Body, "a new program");
    }

    [TestMethod]
    public async Task ARequestOfAKeptProgram_IsGivenItsOwnCallersUser()
    {
        await using var host = await StartedAsync();
        var client = host.Application.GetTestClient();
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(client, HttpMethod.Post, "new")).Status);

        Assert.AreEqual("\"Ada\"", (await SendAsync(client, HttpMethod.Get, "caller")).Body);
        Assert.AreEqual("\"Grace\"", (await SendAsync(client, HttpMethod.Get, "caller", "Grace")).Body, "after a request that completed");

        // a request that failed and left the program kept, then one that ended it.
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Post, "add/abc")).Status);
        Assert.AreEqual("\"Grace\"", (await SendAsync(client, HttpMethod.Get, "caller", "Grace")).Body, "after a request that was refused");
        Assert.AreEqual(HttpStatusCode.InternalServerError, (await SendAsync(client, HttpMethod.Post, "fail")).Status);
        Assert.AreEqual(HttpStatusCode.NotFound, (await SendAsync(client, HttpMethod.Get, "caller", "Grace")).Status);
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(client, HttpMethod.Post, "new", "Grace")).Status);
        Assert.AreEqual("\"Grace\"", (await SendAsync(client, HttpMethod.Get, "caller", "Grace")).Body, "after a request that ended the program");
    }
}
