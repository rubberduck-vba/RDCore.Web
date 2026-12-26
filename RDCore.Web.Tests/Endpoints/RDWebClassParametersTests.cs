using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Directives;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Symbols;
using RDCore.SDK.Model.Symbols.Abstract;
using RDCore.SDK.Model.Symbols.VBProject;
using RDCore.SDK.Model.Types;
using RDCore.SDK.Model.Types.Abstract;
using RDCore.SDK.Model.Types.Complex;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Semantics;
using RDCore.SDK.Workspace;
using RDCore.Web.Diagnostics;
using RDCore.Web.Endpoints;
using RDCore.Web.Hosting;
using System.Collections.Immutable;
using System.Globalization;

namespace RDCore.Web.Tests.Endpoints;

/// <summary>
/// <c>RDW00010</c>: a parameter of an action that <c>'@HttpGet</c> serves whose type no address can give a value to. Each program is given to the editor's
/// analyzer (<see cref="ClassParameterOfGetAnalyzer"/>), as the language server sends each of its modules, and to the host's check at startup
/// (<see cref="RDWebClassParameters.CheckAsync"/>). The editor's facts and the program's signature are both made from the one type of each parameter.
/// </summary>
[TestClass]
public sealed class RDWebClassParametersTests
{
    private static readonly Uri Root = new("file:///c:/app/");

    public TestContext TestContext { get; set; } = null!;

    // a parameter as it is written, and the type the host's binding gives it.
    private sealed record Written(ModuleDocument.Parameter Parameter, VBType Type);

    private static VBClassModuleSymbol ClassModule(string name) => new(Root, Root, name);

    private static VBType ClassOf(string name) => VBClassType.FromClassModule(ClassModule(name));

    // As <declared>: what follows As; "" for no As clause, "n%" for a type hint, "x()" forms for an array.
    private static Written Declared(string name, string declared)
    {
        Written As(string? type, VBType bound, string? qualifier = null) => new(new(name, type, qualifier), bound);
        Written ArrayOf(string type, VBType element) => new(new(name, type) { IsArray = true }, new VBResizableArrayType(element));
        return declared switch
        {
            "Order" => As("Order", ClassOf("Order")),
            "IOrder" => As("IOrder", ClassOf("IOrder")),
            "Collection" => As("Collection", ClassOf("Collection")),
            "Scripting.Dictionary" => As("Dictionary", ClassOf("Dictionary"), "Scripting"),
            "RDWeb.Session" => As("Session", ClassOf("Session"), "RDWeb"),
            "RDWeb.RequestContext" => As("RequestContext", ClassOf("RequestContext"), "RDWeb"),
            "RequestContext" => As("RequestContext", ClassOf("RequestContext")),
            "Object" => As("Object", VBObjectType.TypeInfo),
            "Point" => As("Point", new VBUserDefinedType(ClassModule("Point"), [])),
            "Color" => As("Color", new VBEnumType(ClassModule("Color"))),
            "Missing" => As("Missing", new VBUnknownType()),
            "String" => As("String", VBStringType.TypeInfo),
            "String * 5" => new(new(name, "String") { FixedLength = "5" }, VBStringType.TypeInfo),
            "Long" => As("Long", VBLongType.TypeInfo),
            "%" => new(new(name, null) { TypeHint = "%" }, VBIntegerType.TypeInfo),
            "Boolean" => As("Boolean", VBBooleanType.TypeInfo),
            "Date" => As("Date", VBDateType.TypeInfo),
            "Currency" => As("Currency", VBCurrencyType.TypeInfo),
            "Variant" => As("Variant", VBVariantType.TypeInfo),
            "" => As(null, VBVariantType.TypeInfo),
            "Order()" => ArrayOf("Order", ClassOf("Order")),
            "Byte()" => ArrayOf("Byte", VBByteType.TypeInfo),
            "Variant()" => ArrayOf("Variant", VBVariantType.TypeInfo),
            "Long()" => ArrayOf("Long", VBLongType.TypeInfo),
            "Missing()" => ArrayOf("Missing", new VBUnknownType()),
            _ => throw new AssertFailedException(declared),
        };
    }

    // the controller OrdersController: line 0 '@Controller, then '@KeptMachine id when it keeps machines, a blank line, the annotations of List, List.
    private static RDCoreDocument Controller((string Name, string[] Arguments)[] annotations, bool kept, params Written[] parameters)
    {
        var module = ModuleDocument.Standard("OrdersController").Annotation(RDWebAnnotations.Controller, "api/orders");
        if (kept)
        {
            module.Annotation(RDWebAnnotations.KeptMachine, "id");
        }

        return module.Blank().Member("List", MemberKind.Function, annotations, [.. parameters.Select(written => written.Parameter)]).Build();
    }

    private static (string Name, string[] Arguments)[] Annotations(params string[] written)
        => [.. written.Select(each => each.Split(' ') is [var name, var argument] ? (name, new[] { argument }) : (each, System.Array.Empty<string>()))];

    private static readonly (string Name, string[] Arguments)[] Get = Annotations(RDWebAnnotations.HttpGet);

    private static VBFunctionMemberSymbol Symbol(string procedure, IEnumerable<Written> parameters)
        => new(Root, Root, procedure, ScopeKind.Module, SymbolKindExt.Function, VBStringType.TypeInfo, new SourceRange(0, 0, 0, 1),
            new SourceRange(0, 0, 0, 1), AccessModifier.Public)
        {
            Parameters = [.. parameters.Select(written => written.Parameter.IsParamArray
                ? new ParamArrayParameterSymbol(Root, Root, written.Parameter.Name, new SourceRange(0, 0, 0, 1), new SourceRange(0, 0, 0, 1),
                    ParameterKind.ImplicitByRef)
                : new VBParameterSymbol(Root, Root, written.Parameter.Name, new SourceRange(0, 0, 0, 1), new SourceRange(0, 0, 0, 1),
                    ParameterKind.ExplicitByVal, written.Type, written.Parameter.IsOptional))],
        };

    // the host's facts of a module: one for each parameter of each of its procedures, at the parameter, with the kind of the one type of its name.
    private static ModuleSemanticsDto Facts(Uri module, ModuleParseResult parse, IReadOnlyList<Written> parameters)
        => ModuleSemanticsDto.From(new ModuleSemanticModel(module, [], [])
        {
            Declarations =
            [
                .. parse.SyntaxTree!.Children.OfType<MemberDeclarationNode>()
                    .SelectMany(member => member.Children.OfType<ParameterDeclarationNode>())
                    .Select(node =>
                    {
                        var (kind, isArray) = DeclaredTypeKinds.Of(parameters.Single(written => written.Parameter.Name == node.Name).Type);
                        return new DeclarationFact(new SemanticId(new UriBuilder(module) { Fragment = node.Name }.Uri), node.Name, DeclarationKind.Parameter,
                            AccessModifier.Public, false, node.SourceLocation, null)
                        {
                            TypeKind = kind,
                            IsArray = isArray,
                        };
                    }),
            ],
        });

    // what the editor is given: a context for each module of the document, with its own parse and facts.
    private static AnalyzerFinding[] Editor(RDCoreDocument document, IReadOnlyList<Written> parameters, bool withFacts = true)
        => [.. document.ModuleUris.SelectMany(module =>
        {
            var parse = document.ParseOf(module)!;
            return new ClassParameterOfGetAnalyzer().Analyze(
                new ModuleAnalysisContext(module, parse, withFacts ? Facts(module, parse, parameters) : null));
        })];

    // the startup error of the program, null when it starts, and how many times its schemas were asked for.
    private async Task<(string? Error, int Asked)> Startup(IReadOnlyList<RDCoreDocument> documents, IReadOnlyList<Written> parameters,
        bool statesSchemas = true)
    {
        var asked = 0;
        var program = new ScriptedProgram(() => throw new AssertFailedException("no machine is made"), documents)
        {
            Schemas = prefix =>
            {
                asked++;
                return statesSchemas ? new ProgramJsonSchemas((_, procedure) => Symbol(procedure, parameters), _ => null, prefix) : null;
            },
        };
        try
        {
            await RDWebClassParameters.CheckAsync(program, TestContext.CancellationToken);
            return (null, asked);
        }
        catch (RDWebStartupException exception)
        {
            return (exception.Message, asked);
        }
    }

    private static string Format(string format, params object[] arguments) => string.Format(CultureInfo.CurrentUICulture, format, arguments);

    private static string PhraseOf(string phrase) => phrase switch
    {
        "class" => RDWebResources.ClassParameterOfGet_Class,
        "Object" => RDWebResources.ClassParameterOfGet_Object,
        "array" => RDWebResources.ClassParameterOfGet_Array,
        "UDT" => RDWebResources.ClassParameterOfGet_UserDefinedType,
        _ => throw new AssertFailedException(phrase),
    };

    private static string Message(string parameter, string phrase, bool split = false)
    {
        var advice = Format(split ? RDWebResources.ClassParameterOfGet_Split : RDWebResources.ClassParameterOfGet_UsePost, "List");
        var message = Format(RDWebResources.ClassParameterOfGet_Message, parameter, "List", PhraseOf(phrase), advice);
        return phrase == "class" ? $"{message} {RDWebResources.ClassParameterOfGet_Service}" : message;
    }

    private static string Refusal(string module, int line, string message)
        => Format(RDWebResources.Startup_ClassParameterOfGet, module, line, message);

    [TestMethod]
    [DataRow("Order", "class")]
    [DataRow("IOrder", "class")]
    [DataRow("Collection", "class")]
    [DataRow("Scripting.Dictionary", "class")]
    [DataRow("RDWeb.Session", "class")]
    [DataRow("Object", "Object")]
    [DataRow("Point", "UDT")]
    [DataRow("Order()", "array")]
    [DataRow("Byte()", "array")]
    [DataRow("Variant()", "array")]
    [DataRow("Missing()", "array")]
    public async Task AParameterNoAddressFills_IsAnErrorInTheEditor_AndRefusesTheStart(string declared, string phrase)
    {
        Written[] parameters = [Declared("filter", declared)];
        var document = Controller(Get, kept: false, parameters);

        var finding = Editor(document, parameters).Single();
        var (error, _) = await Startup([document], parameters);

        Assert.AreEqual(RDWebDiagnostics.ClassParameterOfGet, finding.Code);
        Assert.AreEqual(DiagnosticSeverity.Error, finding.Severity);
        Assert.AreEqual(new SourceRange(3, 30, 3, 60), finding.Range);
        Assert.AreEqual(Message("filter", phrase), finding.Message);
        Assert.AreEqual(Refusal("OrdersController", 4, Message("filter", phrase)), error);
    }

    [TestMethod]
    [DataRow("String")]
    [DataRow("String * 5")]
    [DataRow("Long")]
    [DataRow("%")]
    [DataRow("Boolean")]
    [DataRow("Date")]
    [DataRow("Currency")]
    [DataRow("Variant")]
    [DataRow("")]
    [DataRow("RDWeb.RequestContext")]
    [DataRow("RequestContext")]
    public async Task AParameterAnAddressOrRDWebFills_IsLeftAlone_AndNoSchemaIsAskedFor(string declared)
    {
        Written[] parameters = [Declared("filter", declared)];
        var document = Controller(Get, kept: false, parameters);

        var (error, asked) = await Startup([document], parameters);

        Assert.IsEmpty(Editor(document, parameters));
        Assert.IsNull(error);
        Assert.AreEqual(0, asked);
    }

    // an Enum's name looks like a class's, and a type that did not resolve is not known: the binding is asked, and says neither is refused.
    [TestMethod]
    [DataRow("Color")]
    [DataRow("Missing")]
    public async Task AnEnum_OrATypeThatDidNotResolve_IsLeftAlone(string declared)
    {
        Written[] parameters = [Declared("filter", declared)];
        var document = Controller(Get, kept: false, parameters);

        var (error, asked) = await Startup([document], parameters);

        Assert.IsEmpty(Editor(document, parameters));
        Assert.IsNull(error);
        Assert.AreEqual(1, asked);
    }

    // an Optional parameter that no route names runs without a value, and a ParamArray with none.
    [TestMethod]
    [DataRow("Order", true, false, "HttpGet")]
    [DataRow("Object", true, false, "HttpGet")]
    [DataRow("Long()", true, false, "HttpGet")]
    [DataRow("Order", true, false, "HttpGet HttpPost")]
    [DataRow("Variant()", false, true, "HttpGet")]
    public async Task AParameterTheProcedureRunsWithout_IsLeftAlone_AndNoSchemaIsAskedFor(string declared, bool isOptional, bool isParamArray,
        string methods)
    {
        var written = Declared("filter", declared);
        Written[] parameters = [written with { Parameter = written.Parameter with { IsOptional = isOptional, IsParamArray = isParamArray } }];
        var document = Controller(Annotations(methods.Split(' ')), kept: false, parameters);

        var (error, asked) = await Startup([document], parameters);

        Assert.IsEmpty(Editor(document, parameters));
        Assert.IsNull(error);
        Assert.AreEqual(0, asked);
    }

    // the route gives the parameter it names a text, Optional or not, and so does the key of a kept machine.
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    public async Task AParameterTheRouteNames_IsRefused(bool isOptional, bool kept)
    {
        var written = Declared("id", "Order");
        Written[] parameters = [written with { Parameter = written.Parameter with { IsOptional = isOptional } }];
        var document = Controller(Annotations($"{RDWebAnnotations.HttpGet} {{id}}"), kept, parameters);

        var (error, _) = await Startup([document], parameters);

        Assert.AreEqual(Message("id", "class"), Editor(document, parameters).Single().Message);
        Assert.IsNotNull(error);
    }

    [TestMethod]
    public async Task AKeyOfAKeptMachine_ThatIsNoParameter_RefusesNothing()
    {
        Written[] parameters = [Declared("name", "String")];
        var document = Controller(Annotations($"{RDWebAnnotations.HttpGet} {{id}}"), kept: true, parameters);

        var (error, asked) = await Startup([document], parameters);

        Assert.IsEmpty(Editor(document, parameters));
        Assert.IsNull(error);
        Assert.AreEqual(0, asked);
    }

    // only its GET fails, on every request: the message says to split the procedure.
    [TestMethod]
    public async Task AnActionThatAnswersAnotherMethodToo_IsToldToSplit()
    {
        Written[] parameters = [Declared("order", "Order")];
        var document = Controller(Annotations(RDWebAnnotations.HttpGet, RDWebAnnotations.HttpPost), kept: false, parameters);

        var (error, _) = await Startup([document], parameters);

        Assert.AreEqual(Message("order", "class", split: true), Editor(document, parameters).Single().Message);
        Assert.IsNotNull(error);
    }

    [TestMethod]
    public void AnActionOfTwoGets_IsReportedOnce()
    {
        Written[] parameters = [Declared("order", "Order")];
        var document = Controller(Annotations($"{RDWebAnnotations.HttpGet} a", $"{RDWebAnnotations.HttpGet} b"), kept: false, parameters);

        Assert.AreEqual(Message("order", "class"), Editor(document, parameters).Single().Message);
    }

    [TestMethod]
    public async Task EachSuchParameter_IsReported_AndTheStartNamesTheFirst()
    {
        Written[] parameters = [Declared("first", "Order"), Declared("second", "Object")];
        var document = Controller(Get, kept: false, parameters);

        var (error, _) = await Startup([document], parameters);

        CollectionAssert.AreEqual(new[] { Message("first", "class"), Message("second", "Object") },
            Editor(document, parameters).Select(finding => finding.Message).ToArray());
        Assert.AreEqual(Refusal("OrdersController", 4, Message("first", "class")), error);
    }

    // a GET binds no body, whatever '@FromBody names.
    [TestMethod]
    public async Task AFromBodyParameterOfAGet_IsRefused()
    {
        Written[] parameters = [Declared("order", "Order")];
        var document = Controller(Annotations(RDWebAnnotations.HttpGet, $"{RDWebAnnotations.FromBody} order"), kept: false, parameters);

        var (error, _) = await Startup([document], parameters);

        Assert.HasCount(1, Editor(document, parameters));
        Assert.IsNotNull(error);
    }

    [TestMethod]
    [DataRow("HttpPost")]
    [DataRow("HttpPut")]
    [DataRow("HttpPatch")]
    [DataRow("HttpDelete")]
    [DataRow("HttpHead")]
    [DataRow("HttpOptions")]
    public async Task AnActionThatServesNoGet_IsLeftAlone(string method)
    {
        Written[] parameters = [Declared("order", "Order")];
        var document = Controller(Annotations(method), kept: false, parameters);

        var (error, asked) = await Startup([document], parameters);

        Assert.IsEmpty(Editor(document, parameters));
        Assert.IsNull(error);
        Assert.AreEqual(0, asked);
    }

    // without the host's facts, and for a program that states no schemas, the type is not known.
    [TestMethod]
    public async Task WithoutTheHostsFactsOrSchemas_NothingIsSaid()
    {
        Written[] parameters = [Declared("order", "Order")];
        var document = Controller(Get, kept: false, parameters);

        var (error, asked) = await Startup([document], parameters, statesSchemas: false);

        Assert.IsEmpty(Editor(document, parameters, withFacts: false));
        Assert.IsNull(error);
        Assert.AreEqual(1, asked);
    }

    // RequestContext alone is the program's class when it has one: the host, which knows the program's modules, refuses it. The editor, which reads one
    // module, takes it for the library's.
    [TestMethod]
    public async Task AClassOfTheProgramNamedRequestContext_RefusesTheStart()
    {
        Written[] parameters = [Declared("request", "RequestContext")];
        var document = Controller(Get, kept: false, parameters);

        var (error, _) = await Startup([document, ModuleDocument.Class("RequestContext").Build()], parameters);

        Assert.AreEqual(Refusal("OrdersController", 4, Message("request", "class")), error);
        Assert.IsEmpty(Editor(document, parameters));
    }

    [TestMethod]
    public async Task AGetOfABlockOfAFile_IsReportedAtItsLine_AndTheStartNamesTheBlock()
    {
        // 0 the header of Orders; 1 '@Controller; 2 blank; 3 '@HttpGet; 4-5 List; 6 its end.
        var file = new Uri("file:///c:/app/Shop.bas");
        var next = 0;
        SyntaxNodeId Id() => new(file.ToString(), [++next]);
        SourceLocation Lines(int first, int last) => new() { Uri = file, Range = new SourceRange(first, 0, last, 40) };
        SyntaxNode[] Annotated(int line, string name)
            => [new CommentTriviaNode(Id(), Lines(line, line), $"'@{name}"), new AnnotationTriviaNode(Id(), Lines(line, line), name, [])];
        var parameter = new ParameterDeclarationNode(Id(), Lines(4, 4), "filter", ParameterKind.ExplicitByVal,
            Children: [new AsTypeExpressionNode(Id(), Lines(4, 4), "Order")]);
        var document = new RDCoreDocument(file, new ModuleParseResult
        {
            SyntaxTree = new ModuleNode(Id(), Lines(0, 6), []),
            Trivia = [new BlockBoundaryTriviaNode(Id(), Lines(0, 0), FileBlockKind.Module, false, "Module"), .. Annotated(1, RDWebAnnotations.Controller),
                .. Annotated(3, RDWebAnnotations.HttpGet), new BlockBoundaryTriviaNode(Id(), Lines(6, 6), FileBlockKind.Module, true, "Module")],
            BlockModules = [new BlockModule("Orders", ModuleType.StdModule, RDCoreDocument.BlockUri(file, "Orders"), new SourceRange(0, 0, 6, 10),
                new ModuleNode(Id(), Lines(1, 6), [new MemberDeclarationNode(Id(), Lines(4, 5), [parameter], "List", MemberKind.Function,
                    AccessModifier.Public)]))],
        });
        Written[] parameters = [Declared("filter", "Order")];

        var finding = Editor(document, parameters).Single();
        var (error, _) = await Startup([document], parameters);

        Assert.AreEqual(4, finding.Range.Start.Line);
        Assert.AreEqual(Refusal("Orders", 5, Message("filter", "class")), error);
    }
}
