using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Hosting;
using RDCore.Web.Machines;
using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Hosting;

/// <summary>
/// The endpoints of an RD-VBA application served through Kestrel (<see cref="RDWebEndpointRouteBuilderExtensions.MapRDWebEndpoints"/>): what a request
/// binds into the procedure's arguments, and the response each outcome of the procedure answers. The machine's answers are the test's.
/// </summary>
[TestClass]
public sealed class RDWebEndpointsHostingTests
{
    private static readonly RDWebMachinePoolOptions OneMachine = new() { MinMachines = 1, MaxMachines = 1 };

    public TestContext TestContext { get; set; } = null!;

    private static RDWebEndpoint Endpoint(string annotation, string route, params string[] parameters)
        => RDWebEndpoint.FromAnnotation("OrdersController", "api/orders", "Serve", parameters, annotation, route)!;

    // a pool of the one machine, which the test disposes after its application.
    private Task<RDWebMachinePool> PoolOfAsync(ScriptedMachine machine)
        => RDWebMachinePool.StartAsync(new ScriptedProgram(() => machine), OneMachine, TestContext.CancellationToken);

    private Task<RunningApplication> StartAsync(RDWebMachinePool pool, params RDWebEndpoint[] endpoints)
        => RunningApplication.StartAsync(app => app.MapRDWebEndpoints(endpoints, pool), TestContext.CancellationToken);

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    // the endpoints a program's controller declares, read as the host reads them: a program of one standard-module controller with one GET action.
    private static ImmutableArray<RDWebEndpoint> ReadOrders(params string[] moduleAnnotations)
    {
        var document = ModuleDocument.Standard("OrdersController").Annotation(RDWebAnnotations.Controller, "api/orders");
        foreach (var annotation in moduleAnnotations)
        {
            document.Annotation(annotation);
        }

        document.Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long"));
        return RDWebEndpointReader.Read(new ScriptedProgram(() => throw new AssertFailedException("no machine"), [document.Build()]));
    }

    [TestMethod]
    public async Task AnEndpointOfAControllerThatAsksForNoAuthentication_IsMappedAndServed()
    {
        await using var pool = await PoolOfAsync(new ScriptedMachine(_ => ProgramInvocationResult.Returned(JsonValue.Create("order 7"))));
        await using var app = await StartAsync(pool, [.. ReadOrders()]);

        using var response = await app.Client.GetAsync("api/orders/7", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [TestMethod]
    public async Task TheValueAProcedureReturns_IsTheJsonBodyOfTheResponse()
    {
        // what a Scripting.Dictionary of a name and a count is as JSON.
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Returned(new JsonObject { ["name"] = "Duck", ["count"] = 42 }));
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpGet, "summary"));

        using var response = await app.Client.GetAsync("api/orders/summary", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.CancellationToken);
        Assert.AreEqual("Duck", (string?)body?["name"]);
        Assert.AreEqual(42, (int?)body?["count"]);
        var invocation = machine.Invocations.Single();
        Assert.AreEqual("OrdersController", invocation.Module);
        Assert.AreEqual("Serve", invocation.Procedure);
    }

    [TestMethod]
    public async Task AProcedureThatReturnsNull_AnswersJsonNull()
    {
        await using var pool = await PoolOfAsync(new ScriptedMachine(_ => ProgramInvocationResult.Returned(null)));
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpGet, "none"));

        using var response = await app.Client.GetAsync("api/orders/none", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("null", await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    [TestMethod]
    public async Task AProcedureThatReturnsNoValue_AnswersNoContent()
    {
        await using var pool = await PoolOfAsync(new ScriptedMachine(_ => ProgramInvocationResult.Completed()));
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpPost, "ping"));

        using var response = await app.Client.PostAsync("api/orders/ping", null, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
    }

    [TestMethod]
    public async Task TheRouteValues_BindTheirParameters_AsStrings()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpGet, "{id}/lines/{line}", "id", "line"));

        using var response = await app.Client.GetAsync("api/orders/42/lines/A%20B", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        var arguments = machine.Invocations.Single().Arguments;
        Assert.AreEqual(JsonValueKind.String, arguments["id"]!.GetValueKind());
        Assert.AreEqual("42", (string?)arguments["id"]);
        Assert.AreEqual("A B", (string?)arguments["LINE"], "parameters are named without regard to case");
    }

    [TestMethod]
    public async Task AQueryStringValue_BindsTheParameterOfItsName_AndAParameterNothingBinds_GetsNoArgument()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpGet, "{id}", "id", "format", "culture"));

        using var response = await app.Client.GetAsync("api/orders/7?format=short&other=1", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        var arguments = machine.Invocations.Single().Arguments;
        Assert.AreEqual("short", (string?)arguments["format"]);
        Assert.IsFalse(arguments.ContainsKey("culture"));
        Assert.IsFalse(arguments.ContainsKey("other"), "a query value that names no parameter binds nothing");
    }

    [TestMethod]
    public async Task AQueryStringNameGivenTwice_BindsItsValuesJoinedByCommas()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpGet, "tagged", "tag"));

        using var response = await app.Client.GetAsync("api/orders/tagged?tag=a&tag=b", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.AreEqual("a,b", (string?)machine.Invocations.Single().Arguments["tag"]);
    }

    // the endpoint of an action of OrdersController, read from its declaration as the host reads it.
    private static RDWebEndpoint Declared(string annotation, string route, params ModuleDocument.Parameter[] parameters)
    {
        var document = ModuleDocument.Standard("OrdersController").Annotation(RDWebAnnotations.Controller, "api/orders").Blank()
            .Member("Serve", MemberKind.Function, [(annotation, [route])], parameters);
        return RDWebEndpointReader.Read(new ScriptedProgram(() => throw new AssertFailedException("no machine"), [document.Build()])).Single();
    }

    private static ModuleDocument.Parameter Id(string? type, string? hint) => new("id", type) { TypeHint = hint };

    private Task<InMemoryApplication> InMemoryAsync(RDWebMachinePool pool, RDWebEndpoint endpoint)
        => InMemoryApplication.StartAsync(app => app.MapRDWebEndpoints([endpoint], pool), TestContext.CancellationToken);

    private static void AssertRefused(string parameter, (HttpStatusCode Status, string Body) response, ScriptedMachine machine)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, response.Status, response.Body);
        Assert.Contains($"'{parameter}'", (string?)JsonNode.Parse(response.Body)!["detail"] ?? string.Empty, response.Body);
        Assert.IsEmpty(machine.Invocations);
    }

    [TestMethod]
    [DataRow("Long", null, "id=1&id=2")]
    [DataRow("Long", null, "id=1&id=")]
    [DataRow(null, "%", "id=1&id=2")]
    [DataRow("OrderState", null, "id=1&id=2", DisplayName = "an Enum of the program")]
    public async Task SeveralValuesForAParameterThatHoldsOne_AnswerBadRequest_NamingIt_AndRunNothing(string? type, string? hint, string query)
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await InMemoryAsync(pool, Declared(RDWebAnnotations.HttpGet, "one", Id(type, hint)));

        AssertRefused("id", await app.GetAsync($"api/orders/one?{query}", TestContext.CancellationToken), machine);
    }

    [TestMethod]
    [DataRow("String", null, "id=1&id=2")]
    [DataRow("Variant", null, "id=1&id=2")]
    [DataRow(null, null, "id=1&id=2", DisplayName = "no As clause")]
    [DataRow(null, "$", "id=1&id=2")]
    [DataRow("Long", null, "id=1,2", DisplayName = "one value that has a comma")]
    public async Task SeveralValuesForText_AndOneValueForAnyType_ReachTheProcedure(string? type, string? hint, string query)
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await InMemoryAsync(pool, Declared(RDWebAnnotations.HttpGet, "text", Id(type, hint)));

        var response = await app.GetAsync($"api/orders/text?{query}", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.Status, response.Body);
        Assert.AreEqual("1,2", (string?)machine.Invocations.Single().Arguments["id"]);
    }

    [TestMethod]
    public async Task OnlyTheParametersTheQueryStringBinds_AreRefusedForSeveralValues_TheFirstDeclaredIsNamed()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await InMemoryAsync(pool, Declared(RDWebAnnotations.HttpPost, "{id}/lines",
            new("id", "Long"), new("line", "Long"), new("page", "Long"), new("size", "Long")));

        // the route binds id and the body binds line, whatever the query string gives them.
        var refused = await app.PostAsync("api/orders/7/lines?id=1&id=2&line=1&line=2&size=1&size=2&page=1&page=2", "3", TestContext.CancellationToken);
        AssertRefused("page", refused, machine);

        var served = await app.PostAsync("api/orders/7/lines?id=1&id=2&line=1&line=2", "3", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, served.Status, served.Body);
        var arguments = machine.Invocations.Single().Arguments;
        Assert.AreEqual("7", (string?)arguments["id"]);
        Assert.AreEqual(3, (int?)arguments["line"]);
    }

    [TestMethod]
    public async Task APostedJsonBody_BindsTheBodyParameter_AsTheJsonItHolds()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Returned(JsonValue.Create(1)));
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpPost, "{id}/lines", "id", "line"));

        var posted = Json("""{ "item": "duck", "quantity": 3, "gift": true }""");
        using var response = await app.Client.PostAsync("api/orders/7/lines", posted, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var arguments = machine.Invocations.Single().Arguments;
        Assert.AreEqual("7", (string?)arguments["id"]);
        var line = arguments["line"]!.AsObject();
        Assert.AreEqual("duck", (string?)line["item"]);
        Assert.AreEqual(3, (int?)line["quantity"]);
        Assert.IsTrue((bool?)line["gift"]);
    }

    [TestMethod]
    public async Task APostedJsonBody_ReplacesAQueryStringValueOfTheSameName()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpPost, "lines", "line"));

        using var response = await app.Client.PostAsync("api/orders/lines?line=queried", Json("""{ "item": "duck" }"""), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        var line = machine.Invocations.Single().Arguments["line"];
        Assert.AreEqual(JsonValueKind.Object, line!.GetValueKind(), $"the body binds the parameter, not the query string: {line.ToJsonString()}");
        Assert.AreEqual("duck", (string?)line["item"]);
    }

    [TestMethod]
    public async Task APostWithNoBody_ReadsNothing_AndItsBodyParameterBindsFromTheQueryString()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpPost, "lines", "line"));

        // Content-Length: 0, of a media type that a body would be refused for.
        var nothing = new StringContent(string.Empty, Encoding.UTF8, "text/plain");
        using var response = await app.Client.PostAsync("api/orders/lines?line=queried", nothing, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode, "no body is read, so its media type is not checked");
        Assert.AreEqual("queried", (string?)machine.Invocations.Single().Arguments["line"]);
    }

    [TestMethod]
    public async Task APostedJsonBody_BindsTheParameterFromBodyNames_AndTheQueryStringStillBindsTheOthers()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        var endpoint = RDWebEndpoint.FromAnnotation("OrdersController", "api/orders", "Serve", ["id", "notify", "line"], RDWebAnnotations.HttpPost,
            "{id}/lines", "line")!;
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, endpoint);

        using var response = await app.Client.PostAsync("api/orders/7/lines?notify=yes", Json("""{ "item": "duck" }"""), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        var arguments = machine.Invocations.Single().Arguments;
        Assert.AreEqual("duck", (string?)arguments["line"]!["item"]);
        Assert.AreEqual("yes", (string?)arguments["notify"]);
    }

    [TestMethod]
    public async Task APostedBodyThatIsNotValidJson_AnswersBadRequest_AndRunsNothing()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpPost, "lines", "line"));

        using var response = await app.Client.PostAsync("api/orders/lines", Json("{ \"item\": "), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.IsEmpty(machine.Invocations);
    }

    // reads the JSON as a program's conversion does: each key of an object, and the text of each string.
    private static void ReadAll(JsonNode? json)
    {
        IEnumerable<JsonNode?> children = json switch
        {
            JsonObject members => members.Select(member => member.Value),
            JsonArray elements => elements,
            _ => [],
        };
        foreach (var child in children)
        {
            ReadAll(child);
        }

        if (json?.GetValueKind() is JsonValueKind.String)
        {
            Assert.IsNotNull(json.GetValue<string>());
        }
    }

    private Task<InMemoryApplication> InMemoryAsync(RDWebMachinePool pool)
        => InMemoryApplication.StartAsync(app => app.MapRDWebEndpoints([Endpoint(RDWebAnnotations.HttpPost, "lines", "line")], pool),
            TestContext.CancellationToken);

    [TestMethod]
    [DataRow("a key given twice", "{\"a\":1,\"a\":2}")]
    [DataRow("a key given twice, once escaped", "{\"a\":1,\"\\u0061\":2}")]
    [DataRow("a key given twice in a nested object", "{\"x\":{\"a\":1,\"a\":2}}")]
    [DataRow("a key given twice in an array's object", "[0,{\"a\":1,\"a\":2}]")]
    [DataRow("a lone surrogate in a value", "{\"a\":\"\\ud800\"}")]
    [DataRow("a lone surrogate in an array's value", "[\"\\ud800\"]")]
    [DataRow("a lone surrogate as the body", "\"\\ud800\"")]
    [DataRow("a lone surrogate in a key", "{\"\\ud800\":1}")]
    [DataRow("a lone surrogate in a key given twice", "{\"\\ud800\":1,\"\\ud800\":2}")]
    [DataRow("a value that is not UTF-8", "{\"a\":\"\u00ff\"}")]
    [DataRow("a key that is not UTF-8", "{\"\u00ff\":1}")]
    public async Task ABodyThatCannotBeReadWhole_AnswersBadRequest_AndRunsNothing(string what, string body)
    {
        var program = new ScriptedProgram(() => new ScriptedMachine(invocation =>
        {
            ReadAll(invocation.Arguments["line"]);
            return ProgramInvocationResult.Completed();
        }));
        await using var pool = await RDWebMachinePool.StartAsync(program, OneMachine, TestContext.CancellationToken);
        await using var app = await InMemoryAsync(pool);

        var refused = await app.PostAsync("api/orders/lines", body, TestContext.CancellationToken);
        var next = await app.PostAsync("api/orders/lines", "{\"a\":1}", TestContext.CancellationToken);

        TestContext.WriteLine($"ROW fake, {what}: {(int)refused.Status}, next {(int)next.Status}, machines {program.Made.Count}, {refused.Body}");
        Assert.AreEqual(HttpStatusCode.BadRequest, refused.Status, refused.Body);
        Assert.AreEqual(HttpStatusCode.NoContent, next.Status, next.Body);
        Assert.AreEqual(1, program.Made.Single().Invocations.Count, "only the next request ran");
    }

    // JSON that is unusual and valid: how the program's types take it is the conversion's to say.
    private static IEnumerable<(string What, string Body)> ReadableBodies =>
    [
        ("an empty key", "{\"\":1}"),
        ("keys that differ by case", "{\"a\":1,\"A\":2}"),
        ("one key in two objects", "{\"a\":{\"a\":1},\"b\":{\"a\":2}}"),
        ("a number of 400 digits", new string('9', 400)),
        ("a number past a Double", "1e400"),
        ("a negative zero", "-0"),
        ("an array of 100000 elements", $"[{string.Join(',', Enumerable.Repeat("1", 100_000))}]"),
        ("the parser's deepest nesting", new string('[', 64) + new string(']', 64)),
        ("null", "null"),
        ("a scalar", "true"),
    ];

    [TestMethod]
    [DynamicData(nameof(ReadableBodies))]
    public async Task ABodyThatCanBeReadWhole_ReachesTheProcedureAsItWasSent(string what, string body)
    {
        var machine = new ScriptedMachine(invocation =>
        {
            ReadAll(invocation.Arguments["line"]);
            return ProgramInvocationResult.Completed();
        });
        await using var pool = await PoolOfAsync(machine);
        await using var app = await InMemoryAsync(pool);

        var response = await app.PostAsync("api/orders/lines", body, TestContext.CancellationToken);

        TestContext.WriteLine($"ROW fake, {what}: {(int)response.Status}, invocations {machine.Invocations.Count}");
        Assert.AreEqual(HttpStatusCode.NoContent, response.Status, response.Body);
        Assert.AreEqual(body, machine.Invocations.Single().Arguments["line"]?.ToJsonString() ?? "null");
    }

    // the UTF-8 byte order mark some clients write before the text is not part of it.
    [TestMethod]
    public async Task ABodyThatStartsWithAByteOrderMark_IsReadWithoutIt()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await InMemoryAsync(pool);

        byte[] marked = [.. Encoding.UTF8.Preamble, .. "7"u8];
        var response = await app.PostAsync("api/orders/lines", marked, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.Status, response.Body);
        Assert.AreEqual(7, (int?)machine.Invocations.Single().Arguments["line"]);
    }

    [TestMethod]
    [DataRow("{\"a\": ", DisplayName = "text that stops half-way")]
    [DataRow("", DisplayName = "no text, of a length the request does not say")]
    [DataRow("[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]",
        DisplayName = "65 nested arrays, one past the parser's limit")]
    public async Task ABodyTheParserRefuses_AnswersBadRequest_AndRunsNothing(string body)
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await InMemoryAsync(pool);

        var response = await app.PostAsync("api/orders/lines", body, TestContext.CancellationToken, chunked: true);

        TestContext.WriteLine($"ROW fake, refused by the parser, {body.Length} characters: {(int)response.Status}");
        Assert.AreEqual(HttpStatusCode.BadRequest, response.Status, response.Body);
        Assert.IsEmpty(machine.Invocations);
    }

    // the start of a body, whose visitor leaves before the rest of it: the next read fails as the test says.
    private sealed class FailingBody(Exception failure, CancellationTokenSource visitor) : MemoryStream("{\"a\":"u8.ToArray())
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position < Length)
            {
                return await base.ReadAsync(buffer, cancellationToken);
            }

            await visitor.CancelAsync();
            throw failure;
        }

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            var buffer = new byte[bufferSize];
            while (await ReadAsync(buffer, cancellationToken) is > 0 and var count)
            {
                await destination.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
            }
        }
    }

    private sealed class HasBody : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    [TestMethod]
    [DataRow(true, DisplayName = "the request is cancelled")]
    [DataRow(false, DisplayName = "the connection fails")]
    public async Task ABodyThatStopsArriving_EndsTheRequestAsItFailed_AndRunsNothing(bool cancelled)
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        Exception failure = cancelled ? new OperationCanceledException() : new IOException("the connection was reset");
        using var visitor = new CancellationTokenSource();
        await using var services = new ServiceCollection()
            .AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = Environments.Production })
            .BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services, RequestAborted = visitor.Token };
        context.Features.Set<IHttpRequestBodyDetectionFeature>(new HasBody());
        context.Request.ContentType = "application/json";
        context.Request.Body = new FailingBody(failure, visitor);

        Exception? ended = null;
        try
        {
            await RDWebRequests.ServeAsync(context, Endpoint(RDWebAnnotations.HttpPost, "lines", "line"), pool, keptMachines: null);
        }
        catch (Exception exception)
        {
            ended = exception;
        }

        Assert.AreSame(failure, ended);
        Assert.IsEmpty(machine.Invocations);
    }

    [TestMethod]
    public async Task APostedBodyThatIsNotJson_AnswersUnsupportedMediaType_AndRunsNothing()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpPost, "lines", "line"));

        var text = new StringContent("item=duck", Encoding.UTF8, "text/plain");
        using var response = await app.Client.PostAsync("api/orders/lines", text, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.IsEmpty(machine.Invocations);
    }

    // 13 is also the number of a refused argument: without a parameter that was refused, it is the program's error.
    [TestMethod]
    [DataRow(11, "Division by zero", "VBR00011")]
    [DataRow(13, "Type mismatch", "VBR00013")]
    public async Task ARunTimeError_AnswersInternalServerError_WithTheErrorsNumberAndCode(int number, string description, string code)
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.RuntimeError(number, description, code));
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpGet, "ratio"));

        using var response = await app.Client.GetAsync("api/orders/ratio", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.CancellationToken);
        Assert.AreEqual(500, (int?)problem?["status"]);
        Assert.AreEqual(number, (int?)problem?["errorNumber"]);
        Assert.AreEqual(code, (string?)problem?["errorCode"]);
        Assert.AreEqual(description, (string?)problem?["detail"]);
    }

    [TestMethod]
    public async Task ARefusedRequest_AnswersServiceUnavailable_WithWhenToRetry()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Ended(ExecutionOutcome.Refused, "A program is running."));
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpGet, "busy"));

        using var response = await app.Client.GetAsync("api/orders/busy", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.IsGreaterThan(TimeSpan.Zero, response.Headers.RetryAfter?.Delta ?? TimeSpan.Zero, "the response says how long to wait");
    }

    [TestMethod]
    [DataRow(ExecutionOutcome.NotFound)]
    [DataRow(ExecutionOutcome.Halted)]
    [DataRow(ExecutionOutcome.NotImplemented)]
    public async Task AProcedureThatDoesNotComplete_AnswersInternalServerError(ExecutionOutcome outcome)
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Ended(outcome, "It ended."));
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpGet, "ended"));

        using var response = await app.Client.GetAsync("api/orders/ended", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.IsNull(response.Headers.RetryAfter, "a request that ran is not one to retry");
    }

    [TestMethod]
    public async Task AnEndpoint_ServesOnlyItsOwnMethod()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpGet, "summary"));

        using var response = await app.Client.PostAsync("api/orders/summary", Json("{}"), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.IsEmpty(machine.Invocations);
    }

    [TestMethod]
    public async Task AControllerWithNoRoute_ServesTheRequestsForItsNameLessTheControllerSuffix_InAnyCase()
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Completed());
        var endpoint = RDWebEndpoint.FromAnnotation("ThingsController", null, "All", [], RDWebAnnotations.HttpGet, "all")!;
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, endpoint);

        using var response = await app.Client.GetAsync("things/all", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.AreEqual("ThingsController", machine.Invocations.Single().Module);
    }

    [TestMethod]
    public async Task ThroughAPoolOfOneMachine_EveryRequestIsServed()
    {
        var calls = 0;
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Returned(JsonValue.Create(Interlocked.Increment(ref calls))));
        await using var pool = await PoolOfAsync(machine);
        await using var app = await StartAsync(pool, Endpoint(RDWebAnnotations.HttpGet, "next"));

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => app.Client.GetStringAsync("api/orders/next", TestContext.CancellationToken)));

        var numbers = Enumerable.Range(1, 8).Select(number => number.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        CollectionAssert.AreEquivalent(numbers, answers);
    }
}
