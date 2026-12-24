using RDCore.Web.Host;
using RDCore.Web.Hosting;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using static RDCore.Web.Tests.Host.RDWebAuthenticationTests;
using static RDCore.Web.Tests.Host.RDWebStaticPagesTests;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The site's own response headers (<c>RDWeb:ResponseHeaders</c>): the answers that have them, how they are read, which one wins, and each one the host
/// refuses. In process on a test server, with a web root and settings in memory.
/// </summary>
[TestClass]
public sealed class RDWebResponseHeadersTests
{
    public TestContext TestContext { get; set; } = null!;

    // the JSON of settings whose section has this one header.
    private static string Settings(string name, JsonNode value)
        => new JsonObject { ["RDWeb"] = new JsonObject { ["ResponseHeaders"] = new JsonObject { [name] = value } } }.ToJsonString();

    [TestMethod]
    [DataRow("GET", "/about.html", HttpStatusCode.OK, "")]
    [DataRow("GET", "/about.html", HttpStatusCode.NotModified, "")]
    [DataRow("GET", "/guides", HttpStatusCode.MovedPermanently, "")]
    [DataRow("GET", "/nowhere", HttpStatusCode.NotFound, "")]
    [DataRow("GET", "/api/orders/7", HttpStatusCode.OK, """{ "IsResult": false, "Body": "ok" }""")]
    [DataRow("GET", "/api/orders/7", HttpStatusCode.NoContent, """{ "IsResult": true, "StatusCode": 204 }""")]
    [DataRow("GET", "/api/orders/7", HttpStatusCode.InternalServerError, Fails)]
    [DataRow("GET", "/api/orders/closed/7", HttpStatusCode.Unauthorized, "")]
    [DataRow("DELETE", "/api/orders/7", HttpStatusCode.MethodNotAllowed, "")]
    [DataRow("GET", "/swagger/index.html", HttpStatusCode.OK, "")]
    public async Task EveryAnswer_HasTheHeaders(string method, string address, HttpStatusCode status, string answer)
    {
        await using var host = await StartAsync(TestContext.CancellationToken, ["about.html", "guides/index.html", "404.html"],
            [.. Pages, .. Scheme("Site"), "--RDWeb:OpenApi", "true"], SiteProgram(answer), Settings("X-Content-Type-Options", "nosniff"));

        using var response = await SendAsync(host, method, address, TestContext.CancellationToken, Browser,
            ifNoneMatch: status is HttpStatusCode.NotModified ? "*" : null);

        Assert.AreEqual(status, response.StatusCode);
        Assert.AreEqual("nosniff", HeaderOf(response, "X-Content-Type-Options"));
    }

    [TestMethod]
    [DataRow("default-src 'none'; script-src 'self'; frame-ancestors 'none'")]
    [DataRow("geolocation=(),camera=(self \"https://example.com\")")]
    public async Task AValue_IsSentAsItIsWritten(string value)
    {
        await using var fromJson = await StartAsync(TestContext.CancellationToken, ["about.html"], [], settings: Settings("X-Policy", value));
        await using var fromTheCommandLine = await StartAsync(TestContext.CancellationToken, ["about.html"], ["--RDWeb:ResponseHeaders:X-Policy", value]);

        using var first = await SendAsync(fromJson, "GET", "/about.html", TestContext.CancellationToken);
        using var second = await SendAsync(fromTheCommandLine, "GET", "/about.html", TestContext.CancellationToken);

        Assert.AreEqual(value, HeaderOf(first, "X-Policy"));
        Assert.AreEqual(value, HeaderOf(second, "X-Policy"));
    }

    [TestMethod]
    [DataRow("SAMEORIGIN", "SAMEORIGIN")]
    [DataRow("", null)]
    public async Task ALaterSource_ReplacesAHeader_InAnyCase_AndAnEmptyValueRemovesIt(string later, string? sent)
    {
        await using var host = await StartAsync(TestContext.CancellationToken, ["about.html"], ["--RDWeb:ResponseHeaders:x-frame-options", later],
            settings: Settings("X-Frame-Options", "DENY"));

        using var response = await SendAsync(host, "GET", "/about.html", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(sent, HeaderOf(response, "X-Frame-Options"));
    }

    [TestMethod]
    public async Task WhatTheCodeSets_Wins()
    {
        await using var host = await StartAsync(TestContext.CancellationToken, ["assets/app-1a2b.js"], ["--RDWeb:StaticFiles:ImmutableFolder", "assets"],
            settings: Settings("Cache-Control", "no-store"));

        using var response = await SendAsync(host, "GET", "/assets/app-1a2b.js", TestContext.CancellationToken);

        Assert.AreEqual("max-age=31536000, immutable", HeaderOf(response, "Cache-Control"));
    }

    [TestMethod]
    [DataRow("X Policy", "\"secret\"", "name")]
    [DataRow("", "\"secret\"", "name")]
    [DataRow("X-Policy", "\"secret\\r\\nX-Other: 1\"", "value")]
    [DataRow("X-Policy", "\"secret \\u00e9\"", "value")]
    [DataRow("X-Policy", "[ \"secret\" ]", "value")]
    [DataRow("X-Policy", "{ \"script-src\": \"secret\" }", "value")]
    [DataRow("transfer-encoding", "\"secret\"", "server")]
    [DataRow("Content-Length", "\"secret\"", "server")]
    public async Task EachWrongHeader_IsAStartupError_ThatDoesNotShowItsValue(string name, string json, string wrong)
    {
        var format = wrong switch
        {
            "name" => RDWebResources.Hosting_HeaderNameInvalid,
            "value" => RDWebResources.Hosting_HeaderValueInvalid,
            _ => RDWebResources.Hosting_HeaderOfTheServer,
        };

        var exception = await Assert.ThrowsExactlyAsync<RDWebStartupException>(
            () => StartAsync(TestContext.CancellationToken, ["about.html"], [], settings: Settings(name, JsonNode.Parse(json)!)));

        Assert.AreEqual(string.Format(CultureInfo.CurrentUICulture, format, $"RDWeb:ResponseHeaders:{name}"), exception.Message);
        Assert.DoesNotContain("secret", exception.Message);
    }

    [TestMethod]
    [DataRow("\"X-Policy: secret\"", "RDWeb:ResponseHeaders")]
    [DataRow("[ \"X-Policy: secret\" ]", "RDWeb:ResponseHeaders:0")]
    public async Task HeadersWrittenAsOneText_OrAsAList_AreAStartupError(string json, string key)
    {
        var exception = await Assert.ThrowsExactlyAsync<RDWebStartupException>(
            () => StartAsync(TestContext.CancellationToken, ["about.html"], [], settings: $$"""{ "RDWeb": { "ResponseHeaders": {{json}} } }"""));

        Assert.AreEqual(string.Format(CultureInfo.CurrentUICulture, RDWebResources.Hosting_HeaderNameInvalid, key), exception.Message);
    }
}
