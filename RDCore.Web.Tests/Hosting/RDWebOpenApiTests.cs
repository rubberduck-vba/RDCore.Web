using RDCore.SDK.Model;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Symbols;
using RDCore.SDK.Model.Symbols.Abstract;
using RDCore.SDK.Model.Symbols.VBProject;
using RDCore.SDK.Model.Types;
using RDCore.SDK.Model.Types.Abstract;
using RDCore.SDK.Model.Types.Complex;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Hosting;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Hosting;

/// <summary>
/// The OpenAPI document of an application's endpoints (<see cref="RDWebOpenApi.DocumentOf"/>): an operation per endpoint, its parameters, its body and
/// its responses, with the JSON Schemas of the program's procedures, and the components they refer to.
/// </summary>
[TestClass]
public sealed class RDWebOpenApiTests
{
    private static readonly Uri Root = new("file:///c:/app/");
    private static readonly Uri Orders = new("file:///c:/app/#Orders");

    private static SourceRange Line(int line) => new(line, 0, line, 10);

    private static readonly VBClassModuleSymbol OrderModule = new(Root, Root, "Order");
    private static readonly VBClassModuleSymbol ContextModule = new(Root, Root, "RequestContext");

    private static VBClassModuleSymbol Order => OrderModule with
    {
        DefaultInterfaceMembers = [new VBInstanceFieldVariableMemberSymbol(Root, OrderModule.Uri, "Note", Line(1), Line(1), VBStringType.TypeInfo,
            AccessModifier.Public)],
    };

    private static VBClassModuleSymbol Context => ContextModule with
    {
        DefaultInterfaceMembers = [new VBInstanceFieldVariableMemberSymbol(Root, ContextModule.Uri, "Path", Line(1), Line(1), VBStringType.TypeInfo,
            AccessModifier.Public)],
    };

    private static VBParameterSymbol Parameter(string name, VBType type, bool optional = false)
        => new(Root, Orders, name, Line(0), Line(0), ParameterKind.ExplicitByVal, type, optional);

    private static VBFunctionMemberSymbol Function(string name, VBType type, params VBParameterSymbol[] parameters)
        => new(Root, Orders, name, ScopeKind.Module, SymbolKindExt.Function, type, Line(2), Line(2), AccessModifier.Public) { Parameters = [.. parameters] };

    // Orders.Find(context As RequestContext, id As Long, Optional note As String) As Order, and Orders.Place(order As Order) As Order.
    private static VBTypeMemberSymbol? ProcedureOf(string module, string procedure) => (module, procedure) switch
    {
        ("Orders", "Find") => Function("Find", VBClassType.FromClassModule(OrderModule), Parameter("context", VBClassType.FromClassModule(ContextModule)),
            Parameter("id", VBLongType.TypeInfo), Parameter("note", VBStringType.TypeInfo, optional: true)),
        ("Orders", "Place") => Function("Place", VBClassType.FromClassModule(OrderModule), Parameter("order", VBClassType.FromClassModule(OrderModule))),
        _ => null,
    };

    private static VBClassModuleSymbol? ClassModuleOf(VBClassType type) => type.Symbol.Name switch
    {
        "Order" => Order,
        "RequestContext" => Context,
        _ => null,
    };

    private static ProgramJsonSchemas Schemas() => new(ProcedureOf, ClassModuleOf, RDWebOpenApi.SchemaPrefix);

    private static RDWebEndpoint Find(string route = "{id}")
        => RDWebEndpoint.FromAnnotation("Orders", "api/orders", "Find", ["context", "id", "note"], RDWebAnnotations.HttpGet, route,
            contextParameters: ["context"])!;

    private static RDWebEndpoint Place()
        => RDWebEndpoint.FromAnnotation("Orders", "api/orders", "Place", ["order"], RDWebAnnotations.HttpPost, null)!;

    private static JsonObject Document(ProgramJsonSchemas? schemas, bool dispatched, params RDWebEndpoint[] endpoints)
        => RDWebOpenApi.DocumentOf("Shop", endpoints, schemas, dispatched);

    private static JsonObject Operation(JsonObject document, string path, string method) => document["paths"]![path]![method]!.AsObject();

    private static void AreSame(JsonNode? expected, JsonNode? actual)
        => Assert.IsTrue(JsonNode.DeepEquals(expected, actual), $"expected {expected?.ToJsonString() ?? "null"}, was {actual?.ToJsonString() ?? "null"}");

    [TestMethod]
    public void EachEndpoint_IsAnOperationOfItsRoutesPath_NamedByItsModuleAndProcedure_AndTaggedWithItsModule()
    {
        var document = Document(null, dispatched: false, Find("{id:int}"), Place());

        Assert.AreEqual("3.1.1", document["openapi"]!.GetValue<string>());
        Assert.AreEqual("Shop", document["info"]!["title"]!.GetValue<string>());
        CollectionAssert.AreEqual(new[] { "/api/orders/{id}", "/api/orders" }, document["paths"]!.AsObject().Select(path => path.Key).ToArray());
        var find = Operation(document, "/api/orders/{id}", "get");
        Assert.AreEqual("Orders_Find", find["operationId"]!.GetValue<string>());
        AreSame(new JsonArray("Orders"), find["tags"]);
        Assert.AreEqual("Orders_Place", Operation(document, "/api/orders", "post")["operationId"]!.GetValue<string>());
    }

    [TestMethod]
    public void AnOperation_IsSummarizedByItsProceduresDescription_AndEachModulesTag_DescribedByTheModules()
    {
        var games = RDWebEndpoint.FromAnnotation("Games", "api/games", "List", [], RDWebAnnotations.HttpGet, null)!;

        var document = Document(null, dispatched: false, Find() with { Description = "Finds an order.", ControllerDescription = "The orders." },
            Place() with { ControllerDescription = "The orders." }, games);

        var find = Operation(document, "/api/orders/{id}", "get");
        Assert.AreEqual("Finds an order.", find["summary"]!.GetValue<string>());
        Assert.IsNull(find["description"], "the summary, as an xmldoc summary is");
        Assert.IsNull(Operation(document, "/api/orders", "post")["summary"]);
        AreSame(JsonNode.Parse("""[{"name":"Orders","description":"The orders."},{"name":"Games"}]"""), document["tags"]);
    }

    [TestMethod]
    public void AProcedureServedSeveralTimes_HasAnOperationNameForEach()
    {
        var post = RDWebEndpoint.FromAnnotation("Orders", "api/orders", "Find", ["context", "id", "note"], RDWebAnnotations.HttpPost, "{id}/find",
            contextParameters: ["context"])!;

        var document = Document(null, dispatched: false, Find("{id}"), post, Find("by/{id}"));

        Assert.AreEqual("Orders_Find", Operation(document, "/api/orders/{id}", "get")["operationId"]!.GetValue<string>());
        Assert.AreEqual("Orders_Find_post", Operation(document, "/api/orders/{id}/find", "post")["operationId"]!.GetValue<string>());
        Assert.AreEqual("Orders_Find_get", Operation(document, "/api/orders/by/{id}", "get")["operationId"]!.GetValue<string>());
    }

    [TestMethod]
    public void TheRoutesParametersArePathParameters_TheOthersQueryParameters_AndTheRequestsContextIsNone()
    {
        var find = Operation(Document(null, dispatched: false, Find()), "/api/orders/{id}", "get");

        // without the program's schemas, nothing says a parameter is optional.
        AreSame(JsonNode.Parse("""
            [{"name":"id","in":"path","required":true},{"name":"note","in":"query","required":true}]
            """), find["parameters"]);
    }

    // a request without a body binds the body parameter from the query string, so neither is required.
    [TestMethod]
    public void APostsBodyParameter_IsItsRequestBody_AndAQueryParameter_RequiredInNeither()
    {
        var place = Operation(Document(null, dispatched: false, Place()), "/api/orders", "post");

        AreSame(JsonNode.Parse("""[{"name":"order","in":"query","required":false}]"""), place["parameters"]);
        AreSame(JsonNode.Parse("""{"required":false,"content":{"application/json":{}}}"""), place["requestBody"]);
    }

    [TestMethod]
    public void WithTheProgramsSchemas_EachParameterTheBodyAndTheValueHaveTheirSchemas_AndAnOptionalParameterIsNotRequired()
    {
        var reference = new JsonSchemaSet(ClassModuleOf, RDWebOpenApi.SchemaPrefix);
        var order = reference.SchemaOf(VBClassType.FromClassModule(OrderModule));

        var document = Document(Schemas(), dispatched: false, Find(), Place());

        var find = Operation(document, "/api/orders/{id}", "get");
        AreSame(new JsonArray(
            new JsonObject { ["name"] = "id", ["in"] = "path", ["required"] = true, ["schema"] = reference.SchemaOf(VBLongType.TypeInfo) },
            new JsonObject { ["name"] = "note", ["in"] = "query", ["required"] = false, ["schema"] = reference.SchemaOf(VBStringType.TypeInfo) }),
            find["parameters"]);
        AreSame(order, find["responses"]!["200"]!["content"]!["application/json"]!["schema"]);
        var place = Operation(document, "/api/orders", "post");
        AreSame(order, place["requestBody"]!["content"]!["application/json"]!["schema"]);
        AreSame(order, place["parameters"]![0]!["schema"]);
    }

    [TestMethod]
    public void TheComponents_AreTheSchemasTheOperationsReferTo_NotTheRequestsContexts()
    {
        var document = Document(Schemas(), dispatched: false, Find());

        var components = document["components"]!["schemas"]!.AsObject();
        CollectionAssert.AreEquivalent(new[] { "RDWeb.Problem", "Order" }, components.Select(component => component.Key).ToArray());
        var reference = new JsonSchemaSet(ClassModuleOf, RDWebOpenApi.SchemaPrefix);
        reference.SchemaOf(VBClassType.FromClassModule(OrderModule));
        AreSame(reference.Definitions["Order"], components["Order"]);
    }

    public static IEnumerable<object[]> Responses =>
    [
        ["a Function", Find(), false, new[] { "200", "400", "500", "503" }],
        ["a Function given the request's context only", RDWebEndpoint.FromAnnotation("Orders", "api/orders", "Mine", ["context"],
            RDWebAnnotations.HttpGet, "mine", contextParameters: ["context"])!, false, new[] { "200", "500", "503" }],
        ["a Sub", RDWebEndpoint.FromAnnotation("Orders", "api/orders", "Clear", [], RDWebAnnotations.HttpGet, "clear", returnsValue: false)!, false,
            new[] { "204", "500", "503" }],
        ["a POST", Place(), false, new[] { "200", "400", "415", "500", "503" }],
        ["a PUT", RDWebEndpoint.FromAnnotation("Orders", "api/orders", "Replace", ["order"], RDWebAnnotations.HttpPut, null)!, false,
            new[] { "200", "400", "415", "500", "503" }],
        ["a DELETE", RDWebEndpoint.FromAnnotation("Orders", "api/orders", "Remove", ["reason"], RDWebAnnotations.HttpDelete, null)!, false,
            new[] { "200", "400", "500", "503" }],
        ["a DELETE with '@FromBody", RDWebEndpoint.FromAnnotation("Orders", "api/orders", "Remove", ["reason"], RDWebAnnotations.HttpDelete, null,
            "reason")!, false, new[] { "200", "400", "415", "500", "503" }],
        ["a kept machine's", RDWebEndpoint.FromAnnotation("Games", "api/games/{game}", "State", [], RDWebAnnotations.HttpGet, "state",
            keptMachineKey: "game")!, false, new[] { "200", "204", "404", "500", "503" }],
        ["a new kept machine's", RDWebEndpoint.FromAnnotation("Games", "api/games/{game}", "NewGame", [], RDWebAnnotations.HttpPost, "new",
            keptMachineKey: "game", makesMachine: true, returnsValue: false)!, false, new[] { "204", "409", "500", "503" }],
        ["a POST with no body parameter", RDWebEndpoint.FromAnnotation("Orders", "api/orders", "Clear", ["id"], RDWebAnnotations.HttpPost, "{id}")!,
            false, new[] { "200", "400", "500", "503" }],
        ["a dispatched RDWeb.Result", Find() with { ReturnsResult = true }, true, new[] { "default", "400", "500", "503" }],
        ["an RDWeb.Result, not dispatched", Find() with { ReturnsResult = true }, false, new[] { "200", "400", "500", "503" }],
    ];

    [TestMethod]
    [DynamicData(nameof(Responses))]
    public void TheResponses_AreThoseTheHostAnswersWith(string endpointKind, RDWebEndpoint endpoint, bool dispatched, string[] expected)
    {
        var document = Document(null, dispatched, endpoint);
        var (path, item) = document["paths"]!.AsObject().Single();
        var responses = item![endpoint.HttpMethod.ToLowerInvariant()]!["responses"]!.AsObject();

        CollectionAssert.AreEquivalent(expected, responses.Select(response => response.Key).ToArray(), $"{endpointKind} at {path}");
        foreach (var (_, response) in responses.Where(response => response.Key is ['4' or '5', ..]))
        {
            AreSame(JsonNode.Parse("""{"$ref":"#/components/schemas/RDWeb.Problem"}"""), response!["content"]!["application/problem+json"]!["schema"]);
        }
    }

    [TestMethod]
    public void AKeptMachinesKey_ThatNamesNoParameter_IsAStringPathParameter()
    {
        var state = RDWebEndpoint.FromAnnotation("Games", "api/games/{game}", "State", [], RDWebAnnotations.HttpGet, "state", keptMachineKey: "game")!;

        var operation = Operation(Document(Schemas(), dispatched: false, state), "/api/games/{game}/state", "get");

        AreSame(JsonNode.Parse("""[{"name":"game","in":"path","required":true,"schema":{"type":"string"}}]"""), operation["parameters"]);
    }
}
