using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using static RDCore.Web.Tests.Host.RDWebAuthenticationTests;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The pages of the host's web root (<c>RDWeb:StaticFiles</c>): which address finds which file, what an address that matches nothing is answered, and how long
/// a file is kept. In process on a test server, and the web root is in memory: the text of each file is its own path, so that an answer says which file it is.
/// </summary>
[TestClass]
public sealed class RDWebStaticPagesTests
{
    public TestContext TestContext { get; set; } = null!;

    // internal: RDWebResponseHeadersTests shares the site, its program, the host on a test server and the requests.
    internal const string Browser = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";

    internal static readonly string[] Pages = ["--RDWeb:StaticFiles:HtmlPages", "true"];

    // a run-time error, as an answer of the site's program.
    internal const string Fails = "fails";

    // the host started on a test server, with a web root of these files, and the program when one is given. The settings are the JSON of its own file.
    internal static async Task<RDWebHostApplication> StartAsync(CancellationToken cancellationToken, string[] files, string[] args,
        IComposedProgram? program = null, string settings = "{}")
    {
        var webRoot = new InMemoryFileProvider(files.ToDictionary(path => path));
        var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = program is null ? args : ["--RDWeb:Composition", "app.rdcomposition", .. args], ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = "Production",
            },
            (_, _, _) => Task.FromResult(program ?? throw new AssertFailedException("no composition is given")), cancellationToken,
            hostFiles: new InMemoryFileProvider(new Dictionary<string, string> { ["appsettings.json"] = settings }),
            configure: builder =>
            {
                UseTestServerAndKeys(builder);
                builder.Environment.WebRootFileProvider = webRoot;
            });
        await host.Application.StartAsync(cancellationToken);
        return host;
    }

    // a program with Program.Run: GET api/orders/{id}, GET api/orders/closed/{id} for the Admins policy, and the kept machines of api/games/{game}. Each
    // request is answered with the JSON given, or with a run-time error.
    internal static ScriptedProgram SiteProgram(string answer = """{ "IsResult": false, "Body": "ok" }""")
    {
        var orders = ModuleDocument.Standard("Orders").Annotation(RDWebAnnotations.Controller, "api/orders").Blank()
            .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long"))
            .Member("GetClosed", MemberKind.Function, [(RDWebAnnotations.Authorize, ["Admins"]), (RDWebAnnotations.HttpGet, ["closed/{id}"])],
                new ModuleDocument.Parameter("id", "Long"));
        var games = ModuleDocument.Standard("Games").Annotation(RDWebAnnotations.Controller, "api/games/{game}")
            .Annotation(RDWebAnnotations.KeptMachine, "game").Blank()
            .Member("Start", MemberKind.Function, [(RDWebAnnotations.NewMachine, []), (RDWebAnnotations.HttpPost, ["new"])])
            .Member("State", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["state"])]);
        var recorded = Recorded(Site, Policy("Admins", role: "Admin"));
        return new ScriptedProgram(() => new ScriptedMachine(invocation => invocation is { Module: RDWebStartup.ProgramModule }
            ? ProgramInvocationResult.Returned(recorded)
            : answer == Fails
                ? ProgramInvocationResult.RuntimeError(11, "Division by zero", "VBR00011")
                : ProgramInvocationResult.Returned(JsonNode.Parse(answer))), [EntryPoint().Build(), orders.Build(), games.Build()]);
    }

    internal static async Task<HttpResponseMessage> SendAsync(RDWebHostApplication host, string method, string path, CancellationToken cancellationToken,
        string? accept = null, string? ifNoneMatch = null, string? token = null)
    {
        using var message = new HttpRequestMessage(new HttpMethod(method), path);
        foreach (var (name, value) in new[] { ("Accept", accept), ("If-None-Match", ifNoneMatch), ("Authorization", token is null ? null : $"Bearer {token}") })
        {
            if (value is not null)
            {
                message.Headers.TryAddWithoutValidation(name, value);
            }
        }

        return await host.Application.GetTestClient().SendAsync(message, cancellationToken);
    }

    // a header of the answer as it was written; null without it.
    internal static string? HeaderOf(HttpResponseMessage response, string name)
        => response.Headers.NonValidated.TryGetValues(name, out var values) ? values.ToString() : null;

    private Task<RDWebHostApplication> StartAsync(string[] files, string[] args, IComposedProgram? program = null)
        => StartAsync(TestContext.CancellationToken, files, args, program);

    private Task<HttpResponseMessage> SendAsync(RDWebHostApplication host, string method, string path, string? accept = null, string? ifNoneMatch = null,
        string? token = null)
        => SendAsync(host, method, path, TestContext.CancellationToken, accept, ifNoneMatch, token);

    private Task<string> BodyAsync(HttpResponseMessage response) => response.Content.ReadAsStringAsync(TestContext.CancellationToken);

    [TestMethod]
    [DataRow("/about", "about.html")]
    [DataRow("/about?x=1", "about.html")]
    [DataRow("/about.html", "about.html")]
    [DataRow("/v2.5", "v2.5.html")]
    [DataRow("/rubberduck-style%20guide", "rubberduck-style guide.html")]
    [DataRow("/", "index.html")]
    [DataRow("/404", "404.html")]
    [DataRow("/about/", null)]
    [DataRow("/About", null)]
    public async Task AnAddress_FindsItsPage_WithNoRedirect(string address, string? file)
    {
        await using var host = await StartAsync(["index.html", "about.html", "v2.5.html", "rubberduck-style guide.html", "404.html"], Pages);

        using var get = await SendAsync(host, "GET", address);
        using var head = await SendAsync(host, "HEAD", address);

        var expected = file is null ? HttpStatusCode.NotFound : HttpStatusCode.OK;
        Assert.AreEqual(expected, get.StatusCode, "GET");
        Assert.AreEqual(expected, head.StatusCode, "HEAD");
        if (file is not null)
        {
            Assert.AreEqual(file, await BodyAsync(get));
            Assert.AreEqual("text/html", get.Content.Headers.ContentType?.MediaType);
            Assert.AreEqual(file.Length, head.Content.Headers.ContentLength);
        }
    }

    [TestMethod]
    [DataRow("/downloads", true, HttpStatusCode.OK, "downloads.html")]
    [DataRow("/downloads", false, HttpStatusCode.OK, "downloads.html")]
    [DataRow("/downloads/", true, HttpStatusCode.OK, "downloads/index.html")]
    [DataRow("/downloads/", false, HttpStatusCode.NotFound, null)]
    [DataRow("/guides", true, HttpStatusCode.MovedPermanently, null)]
    public async Task APageAndAFolder_OfOneName(string address, bool withIndex, HttpStatusCode status, string? file)
    {
        string[] files = ["downloads.html", "downloads/setup.txt", "guides/index.html"];
        await using var host = await StartAsync(withIndex ? [.. files, "downloads/index.html"] : files, Pages);

        using var response = await SendAsync(host, "GET", address);

        Assert.AreEqual(status, response.StatusCode);
        if (file is not null)
        {
            Assert.AreEqual(file, await BodyAsync(response));
        }
    }

    [TestMethod]
    public async Task TheExactFile_WinsOverItsPage()
    {
        await using var host = await StartAsync(["app.js", "app.js.html"], Pages);

        using var response = await SendAsync(host, "GET", "/app.js");

        Assert.AreEqual("app.js", await BodyAsync(response));
    }

    [TestMethod]
    public async Task APage_HidesAGetRoute_AndLeavesThePostToItsAction()
    {
        var program = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Returned(JsonValue.Create("ran"))),
            [ControllerDocument.Of(new Uri("file:///c:/app/Shop.bas"), "shop", null, new ControllerDocument.Action("Orders", RDWebAnnotations.HttpGet, "orders"),
                new ControllerDocument.Action("Contact", RDWebAnnotations.HttpPost, "contact"))]);
        await using var host = await StartAsync(["shop/orders.html", "shop/contact.html"], Pages, program);

        using var orders = await SendAsync(host, "GET", "/shop/orders");
        using var form = await SendAsync(host, "GET", "/shop/contact");
        using var posted = await SendAsync(host, "POST", "/shop/contact");

        Assert.AreEqual("shop/orders.html", await BodyAsync(orders));
        Assert.AreEqual("shop/contact.html", await BodyAsync(form), "a route of another method does not answer 405 in its place");
        Assert.AreEqual("\"ran\"", await BodyAsync(posted));
        Assert.AreEqual("Contact", program.Made.SelectMany(machine => machine.Invocations).Single().Procedure, "the hidden action never ran");
    }

    // each request has an If-None-Match that any file matches: the page is not a 304, nor a 404 with nothing in it.
    [TestMethod]
    [DataRow("GET", Browser, true)]
    [DataRow("POST", Browser, true)]
    [DataRow("HEAD", Browser, true)]
    [DataRow("GET", "*/*", false)]
    [DataRow("GET", "application/json", false)]
    [DataRow("GET", null, false)]
    [DataRow("POST", null, false)]
    [DataRow("HEAD", "*/*", false)]
    public async Task AnUnmatchedAddress_Is404_WithThePageOrProblemDetails(string method, string? accept, bool page)
    {
        await using var host = await StartAsync(["404.html"], [.. Pages, .. Scheme("Site")], SiteProgram());

        using var response = await SendAsync(host, method, "/nowhere", accept, ifNoneMatch: "*");

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual("no-cache", HeaderOf(response, "Cache-Control"));
        Assert.IsNull(HeaderOf(response, "ETag"));
        Assert.AreEqual(page ? "text/html" : "application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await BodyAsync(response);
        if (page)
        {
            Assert.AreEqual("404.html".Length, response.Content.Headers.ContentLength);
            Assert.AreEqual(method == "HEAD" ? "" : "404.html", body);
        }
        else if (method != "HEAD")
        {
            Assert.AreEqual(404, JsonNode.Parse(body)!["status"]!.GetValue<int>());
            Assert.DoesNotContain("nowhere", body, "the address is not repeated");
        }
    }

    [TestMethod]
    public async Task ASiteWithNo404Page_AnswersABrowserAnEmpty404()
    {
        await using var host = await StartAsync(["about.html"], Pages);

        using var response = await SendAsync(host, "GET", "/nowhere", Browser);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual("", await BodyAsync(response));
    }

    [TestMethod]
    [DataRow("an action's 404", "GET", "/api/orders/7", HttpStatusCode.NotFound)]
    [DataRow("a kept machine's 404", "GET", "/api/games/g1/state", HttpStatusCode.NotFound)]
    [DataRow("no token", "GET", "/api/orders/closed/7", HttpStatusCode.Unauthorized)]
    [DataRow("a reader's token", "GET", "/api/orders/closed/7", HttpStatusCode.Forbidden)]
    [DataRow("another method", "DELETE", "/api/orders/7", HttpStatusCode.MethodNotAllowed)]
    [DataRow("a run-time error", "GET", "/api/orders/7", HttpStatusCode.InternalServerError)]
    public async Task WhatARouteAnswers_IsNotReplaced(string what, string method, string address, HttpStatusCode status)
    {
        var program = SiteProgram(what == "a run-time error" ? Fails : """{ "IsResult": true, "StatusCode": 404 }""");
        await using var host = await StartAsync(["404.html"], [.. Pages, .. Scheme("Site")], program);

        using var response = await SendAsync(host, method, address, Browser, token: what == "a reader's token" ? Token(Ada("Reader")) : null);

        Assert.AreEqual(status, response.StatusCode);
        Assert.AreNotEqual("404.html", await BodyAsync(response));
        Assert.AreNotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    [TestMethod]
    public async Task SwaggersPage_IsStillServed()
    {
        await using var host = await StartAsync(["404.html"], [.. Pages, .. Scheme("Site"), "--RDWeb:OpenApi", "true"], SiteProgram());

        using var response = await SendAsync(host, "GET", $"{RDWebHostApplication.SwaggerPath}/index.html", Browser);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreNotEqual("404.html", await BodyAsync(response));
    }

    [TestMethod]
    public async Task WithNoProgram_TheHostHasItsPagesToo()
    {
        await using var host = await StartAsync(["about.html", "404.html"], Pages);

        using var about = await SendAsync(host, "GET", "/about", Browser);
        using var nowhere = await SendAsync(host, "GET", "/nowhere", Browser);

        Assert.AreEqual("about.html", await BodyAsync(about));
        Assert.AreEqual(HttpStatusCode.NotFound, nowhere.StatusCode);
        Assert.AreEqual("404.html", await BodyAsync(nowhere));
    }

    [TestMethod]
    [DataRow("assets")]
    [DataRow("/assets/")]
    [DataRow("static/assets")]
    public async Task AFileOfTheImmutableFolder_IsKeptForAYear_AndAnyOther_IsAskedAgain(string written)
    {
        const string year = "max-age=31536000, immutable";
        var folder = written.Trim('/');
        await using var host = await StartAsync(["about.html", $"{folder}/app-1a2b.js", $"{folder}x/a.js"],
            [.. Pages, "--RDWeb:StaticFiles:ImmutableFolder", written]);

        using var file = await SendAsync(host, "GET", $"/{folder}/app-1a2b.js");
        using var again = await SendAsync(host, "GET", $"/{folder}/app-1a2b.js", ifNoneMatch: HeaderOf(file, "ETag"));
        using var page = await SendAsync(host, "GET", "/about");
        using var neighbour = await SendAsync(host, "GET", $"/{folder}x/a.js");
        using var gone = await SendAsync(host, "GET", $"/{folder}/gone.js");

        Assert.AreEqual((HttpStatusCode.OK, year), (file.StatusCode, HeaderOf(file, "Cache-Control")));
        Assert.AreEqual((HttpStatusCode.NotModified, year), (again.StatusCode, HeaderOf(again, "Cache-Control")));
        Assert.AreEqual((HttpStatusCode.OK, "no-cache"), (page.StatusCode, HeaderOf(page, "Cache-Control")));
        Assert.AreEqual((HttpStatusCode.OK, "no-cache"), (neighbour.StatusCode, HeaderOf(neighbour, "Cache-Control")));
        Assert.AreEqual((HttpStatusCode.NotFound, "no-cache"), (gone.StatusCode, HeaderOf(gone, "Cache-Control")));
    }

    [TestMethod]
    [DataRow("If-Match", "\"x\"", HttpStatusCode.PreconditionFailed)]
    [DataRow("Range", "bytes=999999999-", HttpStatusCode.RequestedRangeNotSatisfiable)]
    public async Task AnErrorAnswer_OfTheImmutableFolder_IsNotKept(string header, string value, HttpStatusCode status)
    {
        await using var host = await StartAsync(["assets/app-1a2b.js"], ["--RDWeb:StaticFiles:ImmutableFolder", "assets"]);
        using var message = new HttpRequestMessage(HttpMethod.Get, "/assets/app-1a2b.js");
        message.Headers.TryAddWithoutValidation(header, value);

        using var response = await host.Application.GetTestClient().SendAsync(message, TestContext.CancellationToken);

        Assert.AreEqual(status, response.StatusCode);
        Assert.AreEqual("no-cache", HeaderOf(response, "Cache-Control"));
    }

    [TestMethod]
    public async Task WithNoKey_NothingChanges()
    {
        await using var host = await StartAsync(["about.html", "404.html"], []);

        using var address = await SendAsync(host, "GET", "/about", Browser);
        using var script = await SendAsync(host, "GET", "/about");
        using var file = await SendAsync(host, "GET", "/about.html", Browser);

        foreach (var response in new[] { address, script })
        {
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
            Assert.AreEqual("", await BodyAsync(response));
            Assert.IsNull(HeaderOf(response, "Cache-Control"));
        }

        Assert.AreEqual("about.html", await BodyAsync(file));
        Assert.IsNull(HeaderOf(file, "Cache-Control"));
    }

    [TestMethod]
    [DataRow("/")]
    [DataRow("//")]
    public async Task AnImmutableFolderThatIsTheRoot_IsAStartupError(string written)
    {
        const string key = "RDWeb:StaticFiles:ImmutableFolder";

        var exception = await Assert.ThrowsExactlyAsync<RDWebStartupException>(() => StartAsync(["about.html"], [$"--{key}", written]));

        Assert.AreEqual(string.Format(CultureInfo.CurrentUICulture, RDWebResources.Hosting_ImmutableFolderIsTheRoot, key, written), exception.Message);
    }
}
