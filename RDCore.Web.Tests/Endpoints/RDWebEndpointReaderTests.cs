using RDCore.SDK.Extensibility.Annotations;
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
using System.Globalization;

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
    // more is trivia added to it.
    private static (RDCoreDocument Document, BlockModule Greetings, BlockModule Other) FileOfBlocks(params SyntaxNode[] more)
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
                Boundary(8, false), .. Annotated(9, RDWebAnnotations.HttpGet, "bye"), Boundary(12, true), .. more,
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

    // the first file is a controller that starts alone; the block written Partial, in the second, serves nothing.
    [TestMethod]
    public void APartialModule_IsAStartupError_NamingItsFileAndTheModule()
    {
        var (blocks, greetings, other) = FileOfBlocks();
        var document = new RDCoreDocument(new Uri("file:///c:/app/More%20Orders.vbs"),
            blocks.Parse with { BlockModules = [greetings, other with { IsPartial = true }] });
        var program = new ScriptedProgram(() => throw new AssertFailedException("no machine"),
            [Orders().Member("List", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["list"])]).Build(), document]);

        var refused = Assert.ThrowsExactly<RDWebStartupException>(() => RDWebEndpointReader.Read(program));

        Assert.AreEqual(Format(RDWebResources.Startup_PartialModule, "More Orders.vbs", "Other"), refused.Message);
    }

    [TestMethod]
    public void AFunctionDeclaredAsTheLibrarysResult_ReturnsAResult_UnlessTheNameIsATypeOfTheProgram()
    {
        static ModuleDocument Controller() => ModuleDocument.Standard("Reports").Annotation(RDWebAnnotations.Controller, "api")
            .FunctionAs("Qualified", new ModuleDocument.Parameter("", "Result", "RDWeb"), [(RDWebAnnotations.HttpGet, ["qualified"])])
            .FunctionAs("Unqualified", new ModuleDocument.Parameter("", "Result"), [(RDWebAnnotations.HttpGet, ["unqualified"])])
            .FunctionAs("Text", new ModuleDocument.Parameter("", "String"), [(RDWebAnnotations.HttpGet, ["text"])])
            .Member("Clear", MemberKind.Procedure, [(RDWebAnnotations.HttpGet, ["clear"])]);
        static string Returning(params ModuleDocument[] modules)
            => string.Join(" ", RDWebEndpointReader.Read(new ScriptedProgram(() => throw new AssertFailedException("no machine"),
                    [.. modules.Select(module => module.Build())]))
                .Where(endpoint => endpoint.ReturnsResult).Select(endpoint => endpoint.ProcedureName));

        Assert.AreEqual("Qualified Unqualified", Returning(Controller()));
        Assert.AreEqual("Qualified", Returning(Controller(), ModuleDocument.Class("Result")), "an unqualified Result is the program's own");
        Assert.AreEqual("Qualified", Returning(Controller().DeclaredType("Result", MemberKind.UserDefinedType)), "so is a Type of the module");
    }

    // a block is a module of its own: its Enum is its own, and one of the file's own module is another module's.
    [TestMethod]
    [DataRow("nothing", "order")]
    [DataRow("another block", "given")]
    [DataRow("an Enum of the block", "given")]
    [DataRow("an Enum of the file's own module", "order")]
    public void InAClassBlock_AParameterAsConfiguration_IsTheBodys_OnlyWhenTheNameIsATypeOfTheProgram(string configuration, string body)
    {
        // 0 the Enum of the file's own module; 1 '@Controller; 2 Class Orders; 3 its Enum; 4 '@HttpPost; 5-6 Place(given As Configuration, order);
        // 7 End Class; 8 Class Configuration or Other; 9 End Class.
        MemberDeclarationNode[] EnumWhen(string declared, int line)
            => configuration == declared ? [new(Id(), Lines(line, line), [], "Configuration", MemberKind.Enum, AccessModifier.Public)] : [];
        BlockModule Block(string name, int header, int end, params SyntaxNode[] children)
            => new(name, ModuleType.ClassModule, RDCoreDocument.BlockUri(File, name), new SourceRange(header, 0, end, 10),
                new ModuleNode(Id(), Lines(header + 1, end), [.. children]));
        BlockBoundaryTriviaNode Boundary(int line, bool isEnd) => new(Id(), Lines(line, line), FileBlockKind.Class, isEnd, "Class");
        var given = new ParameterDeclarationNode(Id(), Lines(5, 5), "given", Children: [new AsTypeExpressionNode(Id(), Lines(5, 5), "Configuration")]);
        var place = new MemberDeclarationNode(Id(), Lines(5, 6), [given, Parameter("order")], "Place", MemberKind.Function, AccessModifier.Public);
        var parse = new ModuleParseResult
        {
            SyntaxTree = new ModuleNode(Id(), Lines(0, 9), [.. EnumWhen("an Enum of the file's own module", 0)]),
            Trivia =
            [
                .. Annotated(1, RDWebAnnotations.Controller, "api"), Boundary(2, false), .. Annotated(4, RDWebAnnotations.HttpPost), Boundary(7, true),
                Boundary(8, false), Boundary(9, true),
            ],
            BlockModules =
            [
                Block("Orders", 2, 7, [.. EnumWhen("an Enum of the block", 3), place]),
                Block(configuration == "another block" ? "Configuration" : "Other", 8, 9),
            ],
        };

        var endpoints = RDWebEndpointReader.Read(new ScriptedProgram(() => throw new AssertFailedException("no machine"), [new RDCoreDocument(File, parse)]));

        Assert.AreEqual(body, endpoints.Single().BodyParameter);
    }

    // RDCore binds a name to a library's class before an Enum of another module.
    [TestMethod]
    [DataRow("RequestContext", MemberKind.Enum, true, "given")]
    [DataRow("RequestContext", MemberKind.UserDefinedType, true, "given")]
    [DataRow("Configuration", MemberKind.Enum, true, "given")]
    [DataRow("Configuration", MemberKind.UserDefinedType, true, "given")]
    [DataRow("RequestContext", MemberKind.Enum, false, "order")]
    [DataRow("Configuration", MemberKind.Enum, false, "order")]
    public void AParameterOfATypeTheModuleDeclares_NamedAsTheLibrarys_IsTheBodys_AndOneOfAnotherModuleIsNot(string type, MemberKind kind, bool inTheModule,
        string body)
    {
        var orders = Orders().Member("Place", MemberKind.Function, [(RDWebAnnotations.HttpPost, [])], new ModuleDocument.Parameter("given", type),
            new ModuleDocument.Parameter("order", "Variant"));
        var other = ModuleDocument.Standard("Kinds");
        (inTheModule ? orders : other).DeclaredType(type, kind);

        var endpoints = RDWebEndpointReader.Read(new ScriptedProgram(() => throw new AssertFailedException("no machine"), [orders.Build(), other.Build()]));

        Assert.AreEqual(body, endpoints.Single().BodyParameter);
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
    // parameter is ignored.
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

    // each annotation of RDWeb, everywhere it can be written, with what can follow it on its line: the host starts, or says why it does not. The nodes are
    // the ones RDCore's parser makes of the line. A comment after a colon has no row: the parser makes the same nodes as without one.
    [TestMethod]
    [DataRow("nothing", "starts")]
    [DataRow("one argument more", "starts")]
    [DataRow("@Authorize \"Admins\"", "starts, Admins only")]
    [DataRow("note words", "text")]
    [DataRow("needs @Authorize \"Admins\"", "names Authorize")]
    [DataRow("@Authorize \"Admins\" note", "text")]
    [DataRow("no argument", "starts, or missing")]
    [DataRow("a number for its argument", "wrong kind")]
    public void WhatFollowsAnAnnotation_IsRead_OrIsAStartupError_NeverDropped(string after, string expected)
    {
        foreach (var declaration in RDWebAnnotations.Catalogue.Declarations)
        {
            foreach (var target in new[] { AnnotationTargets.Module, AnnotationTargets.Member }.Where(target => declaration.Targets.HasFlag(target)))
            {
                var name = declaration.Name;
                var isMember = target is AnnotationTargets.Member;
                var line = isMember ? 4 : name switch { RDWebAnnotations.Controller => 0, RDWebAnnotations.KeptMachine => 1, _ => 2 };

                // a word after an annotation that takes no argument is written as one, without parentheses.
                var takesNone = declaration.Parameters.Length == 0;
                ExpressionNode[] correct = [.. ArgumentsOf(name).Select(argument => Text(line, argument))];
                ExpressionNode[] word = [new SimpleNameExpressionNode(Id(), Lines(line, line), "word")];
                var admins = Written(line, RDWebAnnotations.Authorize, [Text(line, "Admins")]);
                AnnotationTriviaNode[] annotations = after switch
                {
                    "nothing" => [Written(line, name, correct)],
                    "one argument more" => [Written(line, name, [.. correct, Text(line, "more")]) with { HasParentheses = true }],
                    "@Authorize \"Admins\"" => [Written(line, name, correct), admins],
                    "note words" => [Written(line, name, takesNone ? word : correct) with { Leftover = Leftover(line) }],
                    "needs @Authorize \"Admins\"" => takesNone
                        ? [Written(line, name, word), admins]
                        : [Written(line, name, correct) with { Leftover = Leftover(line, "Authorize") }],
                    "@Authorize \"Admins\" note" => [Written(line, name, correct) with { Leftover = Leftover(line) }, admins with { Leftover = Leftover(line) }],
                    "no argument" => [Written(line, name, [])],
                    _ => [Written(line, name, [new LiteralExpressionNode(Id(), Lines(line, line), new VBLongValue(42))])],
                };

                var owner = isMember ? "Greetings.Save" : "Greetings";
                string Refused(string why) => Format(RDWebResources.Startup_AnnotationArguments, name, owner, line + 1, why);
                var outcome = expected switch
                {
                    "text" => Refused(RDWebResources.Annotation_LeftoverText),
                    "names Authorize" or "wrong kind" when takesNone => Refused(RDWebResources.Annotation_LeftoverText),
                    "names Authorize" => Format(RDWebResources.Startup_AnnotationNotRead, name, "Greetings", line + 1, "Authorize"),
                    "wrong kind" => Refused(Format(RDWebResources.Annotation_ArgumentOfWrongKind, declaration.Parameters[0].Name, "Text")),
                    "starts, or missing" => name is RDWebAnnotations.KeptMachine or RDWebAnnotations.FromBody or RDWebAnnotations.ControllerFactory
                        ? Refused(Format(RDWebResources.Annotation_ArgumentMissing, declaration.Parameters[0].Name))
                        : "starts",
                    _ => expected,
                };

                // a controller's '@AllowAnonymous cancels the '@Authorize written with it (RDWebIllegalAuthorizeTests).
                if (after == "@Authorize \"Admins\"" && name == RDWebAnnotations.AllowAnonymous && !isMember)
                {
                    outcome = Format(RDWebResources.Startup_IllegalAuthorize, "Greetings", line + 1,
                        Format(RDWebResources.IllegalAuthorize_Cancelled, RDWebAnnotations.Authorize));
                }

                Assert.AreEqual(outcome, OutcomeOf(Saves(line, annotations)), $"'@{name} on the {target}, then {after}");
            }
        }
    }

    // an annotation that is not RDWeb's, with text left over that names some: '@Description "Saves it" needs @Authorize "Admins". What it names is refused
    // when it is RDWeb's, in any case, and is not RDWeb's business otherwise.
    [TestMethod]
    [DataRow("Folder", 2, "Authorize", "Authorize", DisplayName = "on the controller")]
    [DataRow("Description", 4, "Authorize", "Authorize", DisplayName = "on the action")]
    [DataRow("todo", 4, "authorize", "authorize", DisplayName = "an annotation nobody declares, and a name in another case")]
    [DataRow("Description", 4, "param,AllowAnonymous", "AllowAnonymous", DisplayName = "the second name")]
    [DataRow("Description", 4, "param,Authorise", null, DisplayName = "no name of RDWeb's")]
    [DataRow("Description", 4, "", null, DisplayName = "no name")]
    public void TextAfterAnAnnotationThatIsNotRDWebs_IsAStartupError_OnlyWhereItNamesOneOfRDWebs(string name, int line, string names, string? unread)
    {
        var leftover = Leftover(line, names.Split(',', StringSplitOptions.RemoveEmptyEntries));
        var annotation = Written(line, name, [Text(line, "Saves it")]) with { Leftover = leftover };

        var expected = unread is null
            ? "starts"
            : Format(RDWebResources.Startup_AnnotationNotRead, name, "Greetings", line + 1, unread);
        Assert.AreEqual(expected, OutcomeOf(Saves(line, annotation)));
    }

    // '@Folder "Web" needs @Authorize "Admins" or '@KeptMachine game needs @Authorize "Admins", anywhere in a module: the annotation the text follows may be
    // attached to a variable, or to nothing. 0 '@Controller; 1 '@KeptMachine; 2; 3 a variable or a constant; 4 blank; 5 '@HttpPost; 6-8 Save; 9 to 10; 11
    // '@HttpGet; 12-14 Load; 15 blank; 16.
    [TestMethod]
    [DataRow("Folder", 2, "variable", true, DisplayName = "above a variable")]
    [DataRow("Folder", 2, "constant", true, DisplayName = "above a constant")]
    [DataRow("Folder", 7, "variable", true, DisplayName = "in a procedure")]
    [DataRow("Folder", 9, "variable", true, DisplayName = "a blank line under it, before the second procedure")]
    [DataRow(RDWebAnnotations.KeptMachine, 10, "variable", true, DisplayName = "a module's annotation above the second procedure")]
    [DataRow("Folder", 16, "variable", true, DisplayName = "after the last procedure")]
    [DataRow("Folder", 2, "variable", false, DisplayName = "in a module that serves no endpoint")]
    public void TextThatNamesAnAnnotation_IsAStartupError_WhereverItIsWritten_InAModuleThatServesAnEndpoint(
        string name, int line, string declared, bool isController)
    {
        SyntaxNode declaration = declared == "variable"
            ? new VariableDeclarationNode(Id(), Lines(3, 3), "db", [])
            : new ConstantDeclarationNode(Id(), Lines(3, 3), "Limit", ConstKind.ModuleMember, []);
        var parse = Parse([declaration, Procedure("Save", 6, 8), Procedure("Load", 12, 14)],
            isController ? Annotated(0, RDWebAnnotations.Controller, "api/{game}") : [],
            Annotated(1, RDWebAnnotations.KeptMachine, "game"),
            Annotated(5, RDWebAnnotations.HttpPost, "save"),
            Annotated(11, RDWebAnnotations.HttpGet, "load"),
            NeedsAuthorize(line, name));

        var expected = isController ? Format(RDWebResources.Startup_AnnotationNotRead, name, "Greetings", line + 1, "Authorize") : "starts";
        Assert.AreEqual(expected, OutcomeOf(parse));
    }

    // the file of blocks has one controller, Greetings: the text in it stops the host, and the text in Other, which serves nothing, does not.
    [TestMethod]
    [DataRow(5, true, DisplayName = "in the controller's block")]
    [DataRow(11, false, DisplayName = "in another block")]
    public void InAFileOfBlocks_TextThatNamesAnAnnotation_IsAStartupError_OnlyInTheBlockThatServesAnEndpoint(int line, bool isRefused)
    {
        var program = new ScriptedProgram(() => throw new AssertFailedException("no machine"), [FileOfBlocks(NeedsAuthorize(line, "Folder")).Document]);

        var expected = isRefused ? Format(RDWebResources.Startup_AnnotationNotRead, "Folder", "Greetings", line + 1, "Authorize") : "starts";
        Assert.AreEqual(expected, OutcomeOf(() => RDWebEndpointReader.Read(program)));
    }

    // a line of one annotation with a correct argument, then: needs @Authorize "Admins".
    private static SyntaxNode[] NeedsAuthorize(int line, string name)
        => [new CommentTriviaNode(Id(), Lines(line, line), $"'@{name}"),
            Written(line, name, [Text(line, "game")]) with { Leftover = Leftover(line, "Authorize") }];

    // 0 '@Controller; 1 '@KeptMachine; 2 a line of the module's; 3 blank; 4 a line of the action's; 5 '@HttpPost; 6 Save(line). The annotations given are the
    // line's, in place of the one it has. The action's route is from the root, so that a '@Controller with no route still has the machine's key.
    private static ModuleParseResult Saves(int line, params AnnotationTriviaNode[] annotations)
    {
        var lines = new SortedDictionary<int, AnnotationTriviaNode[]>
        {
            [0] = [Written(0, RDWebAnnotations.Controller, [Text(0, "api/{game}")])],
            [1] = [Written(1, RDWebAnnotations.KeptMachine, [Text(1, "game")])],
            [5] = [Written(5, RDWebAnnotations.HttpPost, [Text(5, "/api/{game}/save")])],
            [line] = annotations,
        };
        return Parse([Procedure("Save", 6, 8, parameters: "line")],
            [.. lines.Select(written => (SyntaxNode[])[new CommentTriviaNode(Id(), Lines(written.Key, written.Key), "'@"), .. written.Value])]);
    }

    // correct arguments for each annotation, as many as it takes.
    private static string[] ArgumentsOf(string name) => name switch
    {
        RDWebAnnotations.Controller => ["api/{game}"],
        RDWebAnnotations.KeptMachine => ["game"],
        RDWebAnnotations.FromBody => ["line"],
        RDWebAnnotations.Authorize => ["Staff"],
        RDWebAnnotations.ControllerFactory => ["Create"],
        RDWebAnnotations.Service => ["Greetings", "Scoped"],
        RDWebAnnotations.NewMachine or RDWebAnnotations.AllowAnonymous => [],
        _ when RDWebAnnotations.HttpMethodOf(name) is not null => ["act"],
        _ => throw new AssertFailedException($"'@{name} is new: say what its correct arguments are"),
    };

    private static AnnotationTriviaNode Written(int line, string name, ExpressionNode[] arguments) => new(Id(), Lines(line, line), name, [.. arguments]);

    private static LiteralExpressionNode Text(int line, string value) => new(Id(), Lines(line, line), new VBStringValue(value));

    private static AnnotationLeftover Leftover(int line, params string[] names) => new(new SourceRange(line, 41, line, 60)) { Names = [.. names] };

    private static string Format(string format, params object[] arguments) => string.Format(CultureInfo.CurrentUICulture, format, arguments);

    // what the host makes of a module: it starts, with every endpoint for Admins or not, or the startup error's message.
    private static string OutcomeOf(ModuleParseResult parse) => OutcomeOf(() => RDWebEndpointReader.Read(parse, "Greetings"));

    private static string OutcomeOf(Func<IEnumerable<RDWebEndpoint>> read)
    {
        try
        {
            var endpoints = read().ToArray();
            return endpoints.Length > 0 && endpoints.All(endpoint => endpoint.AuthorizePolicies.Contains("Admins")) ? "starts, Admins only" : "starts";
        }
        catch (RDWebStartupException exception)
        {
            return exception.Message;
        }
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
