using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Directives;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.SDK.Workspace;
using RDCore.Web.Endpoints;
using RDCore.Web.Hosting;

namespace RDCore.Web.Tests.Endpoints;

/// <summary>
/// The endpoints a module's annotations declare (<see cref="RDWebEndpointReader"/>). The parses are built as the parser builds them: each annotation inside
/// the comment line that holds it, each parameter a child of its procedure.
/// </summary>
[TestClass]
public sealed class RDWebEndpointReaderTests
{
    private static readonly Uri File = new("file:///c:/app/Greetings.bas");
    private static int _next;

    private static SyntaxNodeId Id() => new(File.ToString(), [Interlocked.Increment(ref _next)]);

    private static SourceLocation Lines(int first, int last) => new() { Uri = File, Range = new SourceRange(first, 0, last, 40) };

    private static MemberDeclarationNode Procedure(string name, int first, int last, MemberKind kind = MemberKind.Function,
        AccessModifier access = AccessModifier.Public, params string[] parameters)
        => new(Id(), Lines(first, last), [.. parameters.Select(Parameter)], name, kind, access);

    private static ParameterDeclarationNode Parameter(string name) => new(Id(), Lines(0, 0), name);

    // a comment line that holds one annotation, as the parser keeps it: the comment, then the annotation inside its range.
    private static SyntaxNode[] Annotated(int line, string name, string? route = null)
    {
        SyntaxNode[] arguments = route is null ? [] : [new LiteralExpressionNode(Id(), Lines(line, line), new VBStringValue(route))];
        return [new CommentTriviaNode(Id(), Lines(line, line), $"'@{name}"), new AnnotationTriviaNode(Id(), Lines(line, line), name, [.. arguments])];
    }

    private static ModuleParseResult Parse(SyntaxNode[] children, params SyntaxNode[][] trivia)
        => new() { SyntaxTree = new ModuleNode(Id(), Lines(0, 30), [.. children]), Trivia = [.. trivia.SelectMany(nodes => nodes)] };

    [TestMethod]
    public void AnHttpGetProcedureOfAController_IsAnEndpoint_OnTheControllersRouteAndItsOwn()
    {
        var parse = Parse([Procedure("Hello", 3, 6, parameters: "name")],
            Annotated(0, RDWebAnnotations.Controller, "api"), Annotated(2, RDWebAnnotations.HttpGet, "hello/{name}"));

        var endpoint = RDWebEndpointReader.Read(parse, "Greetings").Single();

        Assert.AreEqual("GET", endpoint.HttpMethod);
        Assert.AreEqual("/api/hello/{name}", endpoint.Route);
        Assert.AreEqual("Greetings", endpoint.ModuleName);
        Assert.AreEqual("Hello", endpoint.ProcedureName);
        CollectionAssert.AreEqual(new[] { "name" }, endpoint.RouteParameters);
    }

    [TestMethod]
    public void AControllerWithNoRoute_RoutesItsEndpointsUnderTheModulesName()
    {
        var parse = Parse([Procedure("Hello", 3, 6)], Annotated(0, RDWebAnnotations.Controller), Annotated(2, RDWebAnnotations.HttpGet, "hello"));

        Assert.AreEqual("/Greetings/hello", RDWebEndpointReader.Read(parse, "Greetings").Single().Route);
    }

    [TestMethod]
    public void AModuleThatIsNoController_DeclaresNoEndpoint()
    {
        var parse = Parse([Procedure("Hello", 3, 6)], Annotated(2, RDWebAnnotations.HttpGet, "hello"));

        Assert.IsEmpty(RDWebEndpointReader.Read(parse, "Greetings"));
    }

    [TestMethod]
    public void AControllerAnnotationAfterTheFirstProcedure_DoesNotMakeTheModuleAController()
    {
        var parse = Parse([Procedure("Hello", 1, 3), Procedure("Goodbye", 6, 8)],
            Annotated(0, RDWebAnnotations.HttpGet, "hello"),
            Annotated(4, RDWebAnnotations.Controller, "api"),
            Annotated(5, RDWebAnnotations.HttpGet, "goodbye"));

        Assert.IsEmpty(RDWebEndpointReader.Read(parse, "Greetings"));
    }

    [TestMethod]
    [DataRow(AccessModifier.Private)]
    [DataRow(AccessModifier.Friend)]
    public void AProcedureThatIsNotPublic_ServesNoEndpoint(AccessModifier access)
    {
        var parse = Parse([Procedure("Hello", 3, 6, access: access)],
            Annotated(0, RDWebAnnotations.Controller, "api"), Annotated(2, RDWebAnnotations.HttpGet, "hello"));

        Assert.IsEmpty(RDWebEndpointReader.Read(parse, "Greetings"));
    }

    [TestMethod]
    public void AProcedureWithAnImplicitAccessModifier_IsPublic_AndASubServesAnEndpointToo()
    {
        var parse = Parse([Procedure("Ping", 3, 5, MemberKind.Procedure, AccessModifier.Implicit)],
            Annotated(0, RDWebAnnotations.Controller, "api"), Annotated(2, RDWebAnnotations.HttpPost, "ping"));

        Assert.AreEqual("POST", RDWebEndpointReader.Read(parse, "Greetings").Single().HttpMethod);
    }

    [TestMethod]
    public void EachHttpMethodAnnotationOfAProcedure_IsAnEndpoint_InTheOrderWritten_AndOtherAnnotationsAreNone()
    {
        var parse = Parse([Procedure("Hello", 5, 8, parameters: "name")],
            Annotated(0, RDWebAnnotations.Controller, "api"),
            Annotated(2, RDWebAnnotations.HttpGet, "hello/{name}"),
            Annotated(3, "Description", "Greets."),
            Annotated(4, RDWebAnnotations.HttpPost, "hello"));

        var endpoints = RDWebEndpointReader.Read(parse, "Greetings");

        var routes = endpoints.Select(endpoint => $"{endpoint.HttpMethod} {endpoint.Route}").ToArray();
        CollectionAssert.AreEqual(new[] { "GET /api/hello/{name}", "POST /api/hello" }, routes);
        Assert.AreEqual("name", endpoints[1].BodyParameter);
    }

    [TestMethod]
    public void AFromBodyAnnotationOfAProcedure_NamesTheBodyParameterOfItsPost_AndItsGetBindsNone()
    {
        var parse = Parse([Procedure("Save", 5, 8, parameters: ["id", "notify", "order"])],
            Annotated(0, RDWebAnnotations.Controller, "api"),
            Annotated(2, RDWebAnnotations.HttpGet, "orders/{id}"),
            Annotated(3, RDWebAnnotations.HttpPost, "orders/{id}"),
            Annotated(4, RDWebAnnotations.FromBody, "order"));

        var endpoints = RDWebEndpointReader.Read(parse, "Orders");

        Assert.IsNull(endpoints[0].BodyParameter);
        Assert.AreEqual("order", endpoints[1].BodyParameter, "without '@FromBody, the body binds notify, the first parameter the route does not bind");
    }

    [TestMethod]
    public void AKeptMachineAnnotationOfAController_KeysEachOfItsEndpoints_AndNewMachineMakesTheMachineOnlyWhereItIsWritten()
    {
        var parse = Parse([Procedure("NewGame", 4, 6, MemberKind.Procedure), Procedure("Events", 8, 10)],
            Annotated(0, RDWebAnnotations.Controller, "api/games/{game}"),
            Annotated(1, RDWebAnnotations.KeptMachine, "game"),
            Annotated(2, RDWebAnnotations.HttpPost, "new"),
            Annotated(3, RDWebAnnotations.NewMachine),
            Annotated(7, RDWebAnnotations.HttpGet, "events"));

        var endpoints = RDWebEndpointReader.Read(parse, "GamesController");

        CollectionAssert.AreEqual(new[] { "game", "game" }, endpoints.Select(endpoint => endpoint.KeptMachineKey).ToArray());
        CollectionAssert.AreEqual(new[] { true, false }, endpoints.Select(endpoint => endpoint.MakesMachine).ToArray());
    }

    [TestMethod]
    public void AControllerWithoutKeptMachine_KeysNoEndpoint()
    {
        var parse = Parse([Procedure("Hello", 3, 6)], Annotated(0, RDWebAnnotations.Controller, "api"), Annotated(2, RDWebAnnotations.HttpGet, "hello"));

        Assert.IsNull(RDWebEndpointReader.Read(parse, "Greetings").Single().KeptMachineKey);
    }

    [TestMethod]
    public void NewMachineInAControllerWithoutKeptMachine_IsAnEndpointException()
    {
        var parse = Parse([Procedure("Hello", 3, 6)],
            Annotated(0, RDWebAnnotations.Controller, "api"), Annotated(1, RDWebAnnotations.HttpGet, "hello"), Annotated(2, RDWebAnnotations.NewMachine));

        Assert.ThrowsExactly<RDWebEndpointException>(() => RDWebEndpointReader.Read(parse, "Greetings"));
    }

    private static AttributeDirectiveNode PredeclaredId(string value) => new(Id(), Lines(0, 0), "VB_PredeclaredId", value);

    // a controller with a default instance is made for each request by its factory, which the default instance runs: it serves its endpoints as any other.
    [TestMethod]
    [DataRow("True")]
    [DataRow("False")]
    public void AController_ServesItsEndpoints_WhetherOrNotItHasADefaultInstance(string predeclaredId)
    {
        var parse = Parse([PredeclaredId(predeclaredId), Procedure("Hello", 3, 6)],
            Annotated(1, RDWebAnnotations.Controller, "api"), Annotated(2, RDWebAnnotations.HttpGet, "hello"));

        Assert.AreEqual("/api/hello", RDWebEndpointReader.Read(parse, "Greetings").Single().Route);
    }

    [TestMethod]
    public void AClassWithADefaultInstanceThatIsNoController_DeclaresNoEndpoint_AndIsNoError()
    {
        var parse = Parse([PredeclaredId("True"), Procedure("Create", 3, 6)]);

        Assert.IsEmpty(RDWebEndpointReader.Read(parse, "Greetings"));
    }

    // a file of two blocks, Greetings a controller and Other not: 0-1 above Greetings' header; 2 the header; 3 above Hello; 4-6 Hello; 7 the end. 8
    // Other's header; 9 above Bye; 10-11 Bye; 12 the end.
    private static (RDCoreDocument Document, BlockModule Greetings, BlockModule Other) FileOfBlocks()
    {
        BlockModule Block(string name, int header, int end, params SyntaxNode[] children)
            => new(name, ModuleType.StdModule, RDCoreDocument.BlockUri(File, name), new SourceRange(header, 0, end, 10),
                new ModuleNode(Id(), Lines(header + 1, end), [.. children]));
        BlockBoundaryTriviaNode Boundary(int line, bool isEnd) => new(Id(), Lines(line, line), FileBlockKind.Module, isEnd, "Module");

        var greetings = Block("Greetings", 2, 7, Procedure("Hello", 4, 6));
        var other = Block("Other", 8, 12, Procedure("Bye", 10, 11));
        var parse = new ModuleParseResult
        {
            SyntaxTree = new ModuleNode(Id(), Lines(0, 12), []),
            Trivia =
            [
                .. Annotated(0, RDWebAnnotations.Controller, "api"), .. Annotated(1, RDWebAnnotations.HttpGet, "above"), Boundary(2, false),
                .. Annotated(3, RDWebAnnotations.HttpGet, "hello"), Boundary(7, true),
                Boundary(8, false), .. Annotated(9, RDWebAnnotations.HttpGet, "bye"), Boundary(12, true),
            ],
            BlockModules = [greetings, other],
        };
        return (new RDCoreDocument(File, parse), greetings, other);
    }

    [TestMethod]
    public void InAFileOfBlocks_AControllerAnnotationAboveABlocksHeader_MakesThatBlocksModuleAController()
    {
        var (document, greetings, other) = FileOfBlocks();

        var endpoint = RDWebEndpointReader.Read(document.ParseOf(greetings.Uri)!, "Greetings").Single();

        Assert.AreEqual("GET /api/hello", $"{endpoint.HttpMethod} {endpoint.Route}", "an annotation above the header is no member's");
        Assert.IsEmpty(RDWebEndpointReader.Read(document.ParseOf(other.Uri)!, "Other"), "the controller is the block's below it only");
        Assert.IsEmpty(RDWebEndpointReader.Read(document.ParseOf(File)!, "Greetings"));
    }

    [TestMethod]
    public void AProgramsEndpoints_AreThoseOfEveryModuleOfItsDocuments_BlocksIncluded_EachNamedAsItsDocumentNamesIt()
    {
        var orders = new Uri("file:///c:/app/Orders.bas");
        var ordersParse = Parse([Procedure("Find", 3, 6, parameters: "id")],
            Annotated(0, RDWebAnnotations.Controller, "api"), Annotated(2, RDWebAnnotations.HttpGet, "orders/{id}"));
        var program = new ScriptedProgram(() => throw new AssertFailedException("reading the endpoints makes no machine"),
            [new RDCoreDocument(orders, ordersParse), FileOfBlocks().Document]);

        var endpoints = RDWebEndpointReader.Read(program);

        var served = endpoints.Select(endpoint => $"{endpoint.HttpMethod} {endpoint.Route} {endpoint.ModuleName}.{endpoint.ProcedureName}").ToArray();
        CollectionAssert.AreEqual(new[] { "GET /api/orders/{id} Orders.Find", "GET /api/hello Greetings.Hello" }, served,
            "Orders is named by its file, which declares no VB_Name; Greetings by its block's header");
    }

    [TestMethod]
    public void AFunctionDeclaredAsTheLibrarysResult_ReturnsAResult_UnlessTheProgramHasAModuleOfThatName()
    {
        static RDCoreDocument Controller() => ModuleDocument.Standard("Reports").Annotation(RDWebAnnotations.Controller, "api")
            .FunctionAs("Qualified", new ModuleDocument.Parameter("", "Result", "RDWeb"), [(RDWebAnnotations.HttpGet, ["qualified"])])
            .FunctionAs("Unqualified", new ModuleDocument.Parameter("", "Result"), [(RDWebAnnotations.HttpGet, ["unqualified"])])
            .FunctionAs("Text", new ModuleDocument.Parameter("", "String"), [(RDWebAnnotations.HttpGet, ["text"])])
            .Member("Clear", MemberKind.Procedure, [(RDWebAnnotations.HttpGet, ["clear"])])
            .Build();
        static string Returning(params RDCoreDocument[] documents)
            => string.Join(" ", RDWebEndpointReader.Read(new ScriptedProgram(() => throw new AssertFailedException("no machine"), documents))
                .Where(endpoint => endpoint.ReturnsResult).Select(endpoint => endpoint.ProcedureName));

        Assert.AreEqual("Qualified Unqualified", Returning(Controller()));
        Assert.AreEqual("Qualified", Returning(Controller(), ModuleDocument.Class("Result").Build()), "an unqualified Result is the program's own");
    }

    // a standard-module controller with one action: none a dispatch would serve, so only the reader sees what it asks for.
    private static ModuleDocument Orders() => ModuleDocument.Standard("OrdersController").Annotation(RDWebAnnotations.Controller, "api/orders");

    private static RDWebEndpoint[] Read(ModuleDocument document)
        => [.. RDWebEndpointReader.Read(new ScriptedProgram(() => throw new AssertFailedException("no machine"), [document.Build()]))];

    [TestMethod]
    public void AnEndpointsPolicies_AreItsControllersAuthorize_ThenItsActions_InTheOrderWritten_AndAllowAnonymousIsEithers()
    {
        var document = Orders().Annotation(RDWebAnnotations.Authorize).Annotation(RDWebAnnotations.Authorize, "Staff").Blank()
            .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.Authorize, ["Admins"]), (RDWebAnnotations.HttpGet, ["list"])])
            .Member("GetOpen", MemberKind.Function, [(RDWebAnnotations.AllowAnonymous, []), (RDWebAnnotations.HttpGet, ["open"])]);

        var endpoints = Read(document);

        CollectionAssert.AreEqual(new[] { string.Empty, "Staff", "Admins" }, endpoints[0].AuthorizePolicies.ToArray());
        Assert.IsFalse(endpoints[0].AllowsAnonymous);
        CollectionAssert.AreEqual(new[] { string.Empty, "Staff" }, endpoints[1].AuthorizePolicies.ToArray());
        Assert.IsTrue(endpoints[1].AllowsAnonymous);
        Assert.IsTrue(Read(Orders().Annotation(RDWebAnnotations.AllowAnonymous).Blank()
            .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["list"])])).Single().AllowsAnonymous, "the controller's, for each action");
    }

    // an argument written as a name is the string of its text ('@HttpGet orders is '@HttpGet("orders")), and an argument past an annotation's last
    // parameter is a comment, which nothing reads.
    [TestMethod]
    public void AnArgumentWrittenAsAName_IsReadAsItsText_AndOneMoreThanTheAnnotationTakes_IsNotRead()
    {
        var document = ModuleDocument.Standard("Orders").AnnotationWithName(RDWebAnnotations.Controller, "api").Blank()
            .AnnotationWithName(RDWebAnnotations.HttpGet, "orders").Member("List", MemberKind.Function, [])
            .AnnotationWithName(RDWebAnnotations.FromBody, "line")
            .Member("Add", MemberKind.Function, [(RDWebAnnotations.HttpPost, ["lines", "a comment"])], new ModuleDocument.Parameter("id", "Long"),
                new ModuleDocument.Parameter("line", "Variant"));

        var endpoints = Read(document);

        Assert.AreEqual("GET /api/orders", $"{endpoints[0].HttpMethod} {endpoints[0].Route}");
        Assert.AreEqual("POST /api/lines line", $"{endpoints[1].HttpMethod} {endpoints[1].Route} {endpoints[1].BodyParameter}");
    }

    [TestMethod]
    public void AControllerThatAsksForNoAuthentication_IsRead()
    {
        var document = Orders().Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["list"])]).Build();

        var endpoint = RDWebEndpointReader.Read(new ScriptedProgram(() => throw new AssertFailedException("no machine"), [document])).Single();

        Assert.AreEqual("GetOrder", endpoint.ProcedureName);
    }

    [TestMethod]
    public void AnEndpoint_IsDescribedByItsProceduresDescription_AndByItsModulesDescription()
    {
        var document = ModuleDocument.Standard("Reports").Annotation(RDWebAnnotations.Controller, "api")
            .Annotation(DocStrings.ModuleDescriptionAnnotation, "The reports.")
            .Member("Daily", MemberKind.Function, [(DocStrings.MemberDescriptionAnnotation, ["Today's report."]), (RDWebAnnotations.HttpGet, ["daily"])])
            .Member("Weekly", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["weekly"])])
            .Build();

        var endpoints = RDWebEndpointReader.Read(new ScriptedProgram(() => throw new AssertFailedException("no machine"), [document]));

        CollectionAssert.AreEqual(new[] { "Daily: Today's report.", "Weekly: " },
            endpoints.Select(endpoint => $"{endpoint.ProcedureName}: {endpoint.Description}").ToArray());
        Assert.IsTrue(endpoints.All(endpoint => endpoint.ControllerDescription == "The reports."));
    }
}
