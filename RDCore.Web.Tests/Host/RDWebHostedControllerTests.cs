using Microsoft.AspNetCore.Builder;
using RDCore.Runtime.Hosting;
using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Workspace;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using RDCore.Web.Machines;
using RDCore.Web.Tests.Hosting;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// RD-VBA controllers served by the host: the composition <c>rdc compose</c> wrote from <c>Samples/RDWebHosted</c>, loaded as the host loads any, and each
/// request run by the RD-VBA runtime on a machine of the program. <c>OrdersController</c> is a class with a default instance, made by its <c>Create</c>.
/// </summary>
[TestClass]
public sealed class RDWebHostedControllerTests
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

        public ValueTask<ProgramJsonSchemas?> JsonSchemasAsync(string referencePrefix, CancellationToken cancellationToken)
            => program.JsonSchemasAsync(referencePrefix, cancellationToken);

        public ValueTask DisposeAsync() => program.DisposeAsync();
    }

    private static CountedProgram s_program = null!;
    private static RDWebHostApplication s_host = null!;
    private static RunningApplication s_app = null!;

    public TestContext TestContext { get; set; } = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", Composition, "--RDWeb:OpenApi", "true", "--RDWeb:Pool:MinMachines", "1", "--RDWeb:Pool:MaxMachines", "1"],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = "Production",
            },
            async (path, options, token) => s_program = new CountedProgram(await ComposedProgramFile.LoadAsync(path, options, token)),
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

    private async Task<(HttpStatusCode Status, string? MediaType, string Body)> SendAsync(HttpMethod method, string path, string? json = null,
        string? client = null)
    {
        using var message = new HttpRequestMessage(method, path);
        if (client is not null)
        {
            message.Headers.Add("X-Client", client);
        }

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

    // each REST verb's action, given a body wherever the request can carry one: the body is the line where the verb binds it, and binds nothing where it
    // does not (a DELETE without '@FromBody), so RemoveOrder's reason keeps its default.
    [TestMethod]
    [DataRow("PUT", "api/orders/7/lines/2", """{"Item":"duck at 2 on order 7","Quantity":3}""")]
    [DataRow("PATCH", "api/orders/7/lines/2", """{"Item":"duck patched on order 7","Quantity":5}""")]
    [DataRow("DELETE", "api/orders/7", "\"removed 7 (none)\"")]
    [DataRow("DELETE", "api/orders/7?reason=late", "\"removed 7 (late)\"")]
    [DataRow("DELETE", "api/orders/7/lines", "\"removed duck from order 7\"")]
    [DataRow("OPTIONS", "api/orders/7", "\"order 70 (short)\"")]
    public async Task EachVerbsAction_RunsInRDVBA_WithTheBodyItsVerbBinds_AndItsValueIsTheResponse(string method, string path, string expected)
    {
        var (status, mediaType, body) = await SendAsync(new HttpMethod(method), path, """{ "Item": "duck", "Quantity": 3 }""");

        Assert.AreEqual(HttpStatusCode.OK, status);
        Assert.AreEqual("application/json", mediaType);
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(body)), $"{method} {path}: {body}");
    }

    [TestMethod]
    public async Task TheOpenApiDocument_HasAnOperationForEachVerbOfTheProject_AndItsSwaggerPageIsServed()
    {
        var (status, _, body) = await SendAsync(HttpMethod.Get, "openapi/v1.json");

        Assert.AreEqual(HttpStatusCode.OK, status);
        var paths = JsonNode.Parse(body)!["paths"]!.AsObject();
        CollectionAssert.AreEquivalent(new[] { "get", "head", "options", "delete" }, paths["/api/orders/{id}"]!.AsObject().Select(item => item.Key).ToArray());
        CollectionAssert.AreEquivalent(new[] { "put", "patch" }, paths["/api/orders/{id}/lines/{index}"]!.AsObject().Select(item => item.Key).ToArray());
        CollectionAssert.AreEquivalent(new[] { "post", "delete" }, paths["/api/orders/{id}/lines"]!.AsObject().Select(item => item.Key).ToArray());
        Assert.IsNotNull(JsonNode.Parse(body)!["components"]!["schemas"]!["OrderLine"], "the class a body is an object of has its schema");
        StringAssert.Contains(paths["/api/orders/{id}/lines"]!["post"]!["requestBody"]!.ToJsonString(), "#/components/schemas/OrderLine");
        Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "swagger/index.html")).Status);
    }

    [TestMethod]
    public async Task AHeadOfAnAction_RunsIt_AndAnswersItsStatusWithNoBody()
    {
        var (status, _, body) = await SendAsync(HttpMethod.Head, "api/orders/7");

        Assert.AreEqual(HttpStatusCode.OK, status);
        Assert.AreEqual(string.Empty, body);
    }

    [TestMethod]
    public async Task ARunTimeErrorOfAnAction_IsA500_WithTheErrorsNumberInItsProblemDetails()
    {
        var (status, mediaType, body) = await SendAsync(HttpMethod.Get, "api/orders/ratio/0");

        Assert.AreEqual(HttpStatusCode.InternalServerError, status);
        Assert.AreEqual("application/problem+json", mediaType);
        Assert.AreEqual(11, (int?)JsonNode.Parse(body)!["errorNumber"], "1 / 0 is error 11, division by zero");
    }

    // each row's text is sent as Latin-1, so that a character of it past 0x7F is a byte that is not UTF-8.
    private async Task<HttpStatusCode> PostAsync(HttpClient client, string path, string json)
    {
        using var content = new ByteArrayContent(Encoding.Latin1.GetBytes(json)) { Headers = { ContentType = new("application/json") } };
        using var response = await client.PostAsync(path, content, TestContext.CancellationToken);
        return response.StatusCode;
    }

    // the pool has one machine, which serves every request of the row.
    [TestMethod]
    [DataRow("a key given twice", "{\"Item\":\"duck\",\"Item\":\"goose\"}")]
    [DataRow("a lone surrogate in a value", "{\"Item\":\"\\ud800\"}")]
    [DataRow("a lone surrogate in a key", "{\"\\ud800\":1}")]
    [DataRow("a value that is not UTF-8", "{\"Item\":\"\u00ff\"}")]
    public async Task ABodyThatCannotBeReadWhole_AnswersBadRequest_AndRunsNothing(string what, string json)
    {
        const string Good = "{\"Item\":\"duck\",\"Quantity\":3}";
        Assert.AreEqual(HttpStatusCode.OK, await PostAsync(s_app.Client, "api/orders/7/lines", Good), "the machine the row starts with serves");
        var made = s_program.Made;

        var refused = await PostAsync(s_app.Client, "api/orders/7/lines", json);
        var next = await PostAsync(s_app.Client, "api/orders/7/lines", Good);

        TestContext.WriteLine($"ROW pooled, a class, {what}: {(int)refused}, next {(int)next}, "
            + $"more machines {s_program.Made - made}");
        Assert.AreEqual(HttpStatusCode.BadRequest, refused);
        Assert.AreEqual(HttpStatusCode.OK, next);
        Assert.AreEqual(made, s_program.Made);
    }

    private static RDWebEndpoint Kept(string procedure, string body, string[] parameters, bool makesMachine = false)
        => RDWebEndpoint.FromAnnotation("OrdersController", "api/kept/{key}", procedure, parameters, RDWebAnnotations.HttpPost,
            makesMachine ? "new" : procedure, body, "key", makesMachine)!;

    // the program's actions on kept machines, each with a body of the type its parameter is declared: a class, a String and a Long.
    // Slow: each row makes a machine of the program.
    [TestMethod]
    [TestCategory("Slow")]
    [DataRow("a class, a key given twice", "AddLine?id=7", "{\"Item\":\"duck\",\"Item\":\"goose\"}", "{\"Item\":\"duck\"}")]
    [DataRow("a String, a lone surrogate", "RemoveOrder?id=7", "\"\\ud800\"", "\"late\"")]
    [DataRow("a Long, a lone surrogate", "GetOrder", "\"\\ud800\"", "7")]
    public async Task ABodyThatCannotBeReadWhole_OfAKeptMachinesRequest_AnswersBadRequest_AndRunsNothing(string what, string action, string json, string good)
    {
        await using var pool = await RDWebMachinePool.StartAsync(s_program, new() { MinMachines = 0, MaxMachines = 1 }, TestContext.CancellationToken);
        await using var kept = new RDWebKeptMachines(s_program, new());
        RDWebEndpoint[] endpoints =
        [
            Kept("GetOrder", "id", ["id"], makesMachine: true), Kept("GetOrder", "id", ["id"]), Kept("RemoveOrder", "reason", ["id", "reason"]),
            Kept("AddLine", "line", ["id", "line"]),
        ];
        await using var app = await RunningApplication.StartAsync(routes => routes.MapRDWebEndpoints(endpoints, pool, kept), TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.OK, await PostAsync(app.Client, "api/kept/k1/new", "7"), "the key's machine is made");
        var made = s_program.Made;

        var refused = await PostAsync(app.Client, $"api/kept/k1/{action}", json);
        var next = await PostAsync(app.Client, $"api/kept/k1/{action}", good);

        TestContext.WriteLine($"ROW kept, {what}: {(int)refused}, next {(int)next}, "
            + $"more machines {s_program.Made - made}");
        Assert.AreEqual(HttpStatusCode.BadRequest, refused);
        Assert.AreEqual(HttpStatusCode.OK, next);
        Assert.AreEqual(made, s_program.Made);
    }

    [TestMethod]
    public async Task TheSameActionWithoutTheError_AnswersItsValue()
    {
        var (status, _, body) = await SendAsync(HttpMethod.Get, "api/orders/ratio/4");

        Assert.AreEqual(HttpStatusCode.OK, status);
        Assert.AreEqual(0.25, (double?)JsonNode.Parse(body), "the 500 above is the error's, not the action's");
    }

    [TestMethod]
    public async Task AnErrorStatusAnActionReturns_IsItsStatus_WithItsMessageAsTheProblemDetailsDetail()
    {
        var (status, mediaType, body) = await SendAsync(HttpMethod.Get, "api/orders/7/state");

        Assert.AreEqual(HttpStatusCode.NotFound, status);
        Assert.AreEqual("application/problem+json", mediaType);
        var problem = JsonNode.Parse(body)!.AsObject();
        Assert.AreEqual(404, (int?)problem["status"]);
        Assert.AreEqual("No order 7.", (string?)problem["detail"]);
    }

    [TestMethod]
    public async Task AnyOtherStatusAnActionReturns_IsItsStatus_WithItsMessageAsTheBody()
    {
        var (status, mediaType, body) = await SendAsync(HttpMethod.Get, "api/orders/12/state");

        Assert.AreEqual(HttpStatusCode.Accepted, status);
        Assert.AreEqual("application/json", mediaType);
        Assert.AreEqual("Order 12 is queued.", (string?)JsonNode.Parse(body));
    }

    // HookedController Implements RDWeb.IRequestHook and RDWeb.IErrorHook: the host calls each through the interface of the RDWeb library.
    [TestMethod]
    public async Task ARequestHookThatGivesAResult_IsTheResponse_AndTheActionDoesNotRun()
    {
        var (status, mediaType, body) = await SendAsync(HttpMethod.Get, "api/hooked/ratio/0");

        Assert.AreEqual(HttpStatusCode.BadRequest, status, "with no X-Client header, OnRequest answers before the action's division by zero");
        Assert.AreEqual("application/problem+json", mediaType);
        Assert.AreEqual("X-Client is missing.", (string?)JsonNode.Parse(body)!["detail"]);
    }

    [TestMethod]
    public async Task ARequestHookThatGivesNothing_LetsTheActionRun()
    {
        var (status, _, body) = await SendAsync(HttpMethod.Get, "api/hooked/ratio/4", client: "tests");

        Assert.AreEqual(HttpStatusCode.OK, status);
        Assert.AreEqual(0.25, (double?)JsonNode.Parse(body));
    }

    [TestMethod]
    public async Task AnErrorHook_AnswersTheActionsRunTimeError_WithItsNumberAndTheRequestsPath()
    {
        var (status, mediaType, body) = await SendAsync(HttpMethod.Get, "api/hooked/ratio/0", client: "tests");

        Assert.AreEqual((HttpStatusCode)422, status, "OnError's result, where a controller with no error hook answers 500");
        Assert.AreEqual("application/problem+json", mediaType);
        StringAssert.StartsWith((string?)JsonNode.Parse(body)!["detail"], "Error 11 at /api/hooked/ratio/0: ", "1 / 0 is error 11, division by zero");
    }
}
