using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using RDCore.Web.Runtime.Http;
using RDCore.Web.Tests.Hosting;

namespace RDCore.Web.Tests.Runtime.Http;

/// <summary>
/// RDWeb's HTTP client over real sockets: a Kestrel server on the loopback address, which the client reaches through its own
/// <see cref="SocketsHttpHandler"/>. An integration test, in the Slow category: the unit tests send to a server in memory.
/// </summary>
[TestClass]
[TestCategory("Slow")]
public sealed class RDWebHttpClientIntegrationTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task OverALoopbackSocket_TheClientSendsReadsAndFollowsARedirect_AndAClosedPortIsHttpCannotConnect()
    {
        Uri address;
        using var client = new RDWebHttpClient(new RDWebHttpOptions());
        await using (var server = await RunningApplication.StartAsync(app =>
        {
            app.MapGet("/start", () => Results.Redirect("/echo?name=caf%C3%A9"));
            app.MapGet("/echo", (HttpRequest request) => Results.Text($"{request.Query["name"]} {request.Headers.UserAgent}", "text/plain; charset=utf-8"));
        }, TestContext.CancellationToken))
        {
            address = server.Client.BaseAddress!;
            var request = client.Create("GET", new Uri(address, "/start").AbsoluteUri, string.Empty, out _, out _)!;

            var outcome = await Task.Run(() => client.Send(request, TestContext.CancellationToken), TestContext.CancellationToken);

            Assert.AreEqual(200, outcome.Response?.StatusCode, $"{outcome.Error} {outcome.Verbose}");
            StringAssert.StartsWith(outcome.Response!.Text, "café RDCore.Web/");
        }

        var closed = client.Create("GET", new Uri(address, "/echo").AbsoluteUri, string.Empty, out _, out _)!;
        var refused = await Task.Run(() => client.Send(closed, TestContext.CancellationToken), TestContext.CancellationToken);

        Assert.AreEqual(HttpError.httpCannotConnect, refused.Error, refused.Verbose);
    }
}
