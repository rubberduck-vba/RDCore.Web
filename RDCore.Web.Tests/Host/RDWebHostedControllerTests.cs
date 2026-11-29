using Microsoft.AspNetCore.Builder;
using RDCore.Web.Host;
using RDCore.Web.Tests.Hosting;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// RD-VBA controllers served by the host: the composition <c>rdc compose</c> wrote from <c>library/RDWebHosted</c>, loaded as the host loads any, and each
/// request run by the RD-VBA runtime on a machine of the program. <c>OrdersController</c> is a class with a default instance, made by its <c>Create</c>.
/// </summary>
[TestClass]
public sealed class RDWebHostedControllerTests
{
    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebHosted.rdcomposition");

    private static RDWebHostApplication s_host = null!;
    private static RunningApplication s_app = null!;

    public TestContext TestContext { get; set; } = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", Composition], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production",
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

    private async Task<(HttpStatusCode Status, string? MediaType, string Body)> SendAsync(HttpMethod method, string path, string? json = null)
    {
        using var message = new HttpRequestMessage(method, path);
        if (json is not null)
        {
            message.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var response = await s_app.Client.SendAsync(message, TestContext.CancellationToken);
        return (response.StatusCode, response.Content.Headers.ContentType?.MediaType, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    [TestMethod]
    [DataRow("api/orders/7?format=long", "\"order 70 (long)\"")]
    [DataRow("api/orders/7", "\"order 70 (short)\"")]
    public async Task AGetAction_RunsInRDVBA_WithItsRouteAndQueryArguments_AndItsValueIsTheResponse(string path, string expected)
    {
        var (status, mediaType, body) = await SendAsync(HttpMethod.Get, path);

        Assert.AreEqual(HttpStatusCode.OK, status);
        Assert.AreEqual("application/json", mediaType);
        Assert.AreEqual(expected, body, "GetOrder multiplies the route's id by 10, and an Optional parameter the query string does not give has its default");
    }

    [TestMethod]
    [DataRow("api/orders/7/lines", 3)]
    [DataRow("api/orders/7/lines?twice=true", 6)]
    public async Task APostAction_RunsInRDVBA_WithItsBodyAsAnObjectOfItsClass_AndTheObjectItReturnsIsTheResponse(string path, int quantity)
    {
        var (status, mediaType, body) = await SendAsync(HttpMethod.Post, path, """{ "Item": "duck", "Quantity": 3 }""");

        Assert.AreEqual(HttpStatusCode.OK, status);
        Assert.AreEqual("application/json", mediaType);
        var line = JsonNode.Parse(body)!.AsObject();
        Assert.AreEqual("duck on order 7", (string?)line["Item"]);
        Assert.AreEqual(quantity, (int?)line["Quantity"]);
    }

    [TestMethod]
    public async Task ARunTimeErrorOfAnAction_IsA500_WithTheErrorsNumberInItsProblemDetails()
    {
        var (status, mediaType, body) = await SendAsync(HttpMethod.Get, "api/orders/ratio/0");

        Assert.AreEqual(HttpStatusCode.InternalServerError, status);
        Assert.AreEqual("application/problem+json", mediaType);
        Assert.AreEqual(11, (int?)JsonNode.Parse(body)!["errorNumber"], "1 / 0 is error 11, division by zero");
    }

    [TestMethod]
    public async Task TheSameActionWithoutTheError_AnswersItsValue()
    {
        var (status, _, body) = await SendAsync(HttpMethod.Get, "api/orders/ratio/4");

        Assert.AreEqual(HttpStatusCode.OK, status);
        Assert.AreEqual(0.25, (double?)JsonNode.Parse(body), "the 500 above is the error's, not the action's");
    }
}
