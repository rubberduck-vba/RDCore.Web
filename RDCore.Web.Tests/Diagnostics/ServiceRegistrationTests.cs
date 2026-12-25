using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.AST.Statements;
using RDCore.SDK.Model.Errors;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.SDK.Workspace;
using RDCore.Web.Diagnostics;

namespace RDCore.Web.Tests.Diagnostics;

/// <summary>
/// <c>RDW00011</c> (<see cref="ServiceRegistrationAnalyzer"/>): a registration of <c>Program</c>, <c>services.AddScoped "IClock", "SystemClock"</c>, and
/// what the program's other modules declare. The parses are built as the parser builds them: a call statement whose callee is the member access and whose
/// arguments are the call's own, or, with <c>Call</c>, those of an index expression that is the callee.
/// </summary>
[TestClass]
public sealed class ServiceRegistrationTests
{
    private const string Clock = "\"IClock\"";

    private static readonly Uri File = new("file:///c:/app/Program.bas");
    private static readonly SourceRange ServiceRange = new(6, 30, 6, 38);
    private static readonly SourceRange FactoryRange = new(6, 40, 6, 58);
    private static int _next;

    private static SyntaxNodeId Id() => new(File.ToString(), [Interlocked.Increment(ref _next)]);

    private static SourceLocation At(SourceRange range) => new() { Uri = File, Range = range };

    private static SourceLocation Line(int line) => At(new SourceRange(line, 0, line, 60));

    private static ModuleDocument.Parameter Returns(string? type, string? qualifier = null) => new(string.Empty, type, qualifier);

    // the program's classes, SystemClock and WallClock clocks and FileAudit none, and its functions, one for each way to declare what is returned.
    private static ModuleDocument[] Others()
        => [
            ModuleDocument.Class("IClock").Predeclared(), ModuleDocument.Class("IWatch").Predeclared(), ModuleDocument.Class("IAudit").Predeclared(),
            ModuleDocument.Class("SystemClock").Predeclared().Implements("IClock").Function("Create"),
            ModuleDocument.Class("WallClock").Predeclared().Implements("IClock").Implements("IWatch"),
            ModuleDocument.Class("FileAudit").Predeclared().Implements("IAudit"),
            ModuleDocument.Standard("Factories").Sub("Start")
                .FunctionAs("Clock", Returns("IClock"), []).FunctionAs("Built", Returns("SystemClock"), [])
                .FunctionAs("Audit", Returns("FileAudit"), []).FunctionAs("Watch", Returns("IWatch"), [])
                .FunctionAs("Late", Returns("Object"), []).FunctionAs("Loose", Returns("Variant"), []).FunctionAs("Bare", Returns(null), [])
                .FunctionAs("Foreign", Returns("Stranger"), []).FunctionAs("Shared", Returns("FileAudit", "Shop"), []),
        ];

    private static SimpleNameExpressionNode Name(string name, SourceRange? at = null) => new(Id(), At(at ?? new SourceRange(6, 4, 6, 28)), name);

    // an argument as it is written: "text" in quotes, New Class, or a name.
    private static ExpressionNode Argument(string written, SourceRange at)
        => written[0] == '"' ? new LiteralExpressionNode(Id(), At(at), new VBStringValue(written.Trim('"')))
            : written.StartsWith("New ", StringComparison.Ordinal) ? new NewExpressionNode(Id(), At(at), Name(written[4..], at))
            : Name(written, at);

    // an expression as it is written: a name, or a member of what is before its last dot, which is a With block's when nothing is.
    private static ExpressionNode? Expression(string written)
        => written.Length == 0 ? null
            : written.LastIndexOf('.') is var dot and >= 0
                ? new MemberAccessExpressionNode(Id(), Line(6), Expression(written[..dot]), Name(written[(dot + 1)..]))
                : Name(written);

    private static CallStatementNode Call(string callee, params ExpressionNode[] arguments) => new(Id(), Line(6), Expression(callee)!, [.. arguments], false);

    private static CallStatementNode Registration(string service, string factory, string callee = "services.AddScoped")
        => Call(callee, Argument(service, ServiceRange), Argument(factory, FactoryRange));

    private static WithStatementNode With(string expression, SyntaxNode statement)
        => new(Id(), Line(6), Expression(expression)!, new StatementBlock([statement]));

    private static ParameterDeclarationNode Parameter(string name, string type, string? qualifier = "RDWeb")
        => new(Id(), Line(5), name, ParameterKind.ExplicitByVal, Children: [new AsTypeExpressionNode(Id(), Line(5), type, qualifier)]);

    private static VariableDeclarationNode Variable(string name, string type, string? qualifier = null)
        => new(Id(), Line(1), name, [new AsTypeExpressionNode(Id(), Line(1), type, qualifier)]);

    // the module Program: what it declares, and its procedure, given the builder and its services, whose body is the statements.
    private static ModuleParseResult Program(SyntaxNode[] declared, params SyntaxNode[] body)
        => new()
        {
            SyntaxTree = new ModuleNode(Id(), At(new SourceRange(0, 0, 20, 0)),
            [
                .. declared,
                new MemberDeclarationNode(Id(), At(new SourceRange(5, 0, 9, 7)),
                    [Parameter("builder", "WebApplicationBuilder"), Parameter("services", "ServiceCollection"), .. body], "Run", MemberKind.Procedure,
                    AccessModifier.Public),
            ]),
        };

    private static AnalyzerFinding[] Findings(ModuleParseResult program, IEnumerable<ModuleDocument>? others = null, params RDCoreReference[] references)
    {
        var modules = (others ?? Others()).Select(module => module.Build()).Select(document
            => new ModuleAnalysisContext(document.File, document.Parse, null)
            {
                ModuleName = document.NameOf(document.File)!, ModuleKind = document.KindOf(document.File)!.Value,
            });
        return [.. new ServiceRegistrationAnalyzer().Analyze(new ProjectModulesAnalysisContext(new Uri("file:///c:/app/.rdproj"),
            new RDCoreProject { References = references },
            [new ModuleAnalysisContext(File, program, null) { ModuleName = "Program", ModuleKind = ModuleType.StdModule }, .. modules]))];
    }

    private static AnalyzerFinding[] Findings(params SyntaxNode[] body) => Findings(Program([], body));

    [TestMethod]
    [DataRow("\"SystemClok\"", "SystemClok", DisplayName = "no class")]
    [DataRow("\"Clock\"", "Factories.Clock", DisplayName = "a function without its module: its full name")]
    [DataRow("\"Factories.Clok\"", "Factories.Clok", DisplayName = "no function")]
    [DataRow("\"Factories.Start\"", "Factories.Start", DisplayName = "a Sub")]
    [DataRow("\"SystemClock.Create\"", "SystemClock.Create", DisplayName = "a function of a class")]
    [DataRow("\"FileAudit\"", "FileAudit", DisplayName = "a class that is not the service")]
    [DataRow("FileAudit", "FileAudit", DisplayName = "the default instance of a class that is not the service")]
    [DataRow("\"Factories.Audit\"", "FileAudit", DisplayName = "a function that returns another class")]
    public void ARegistrationThatProvidesNoService_IsAWarning_AtItsSecondArgument_ThatNamesWhatIsWrong(string factory, string named)
    {
        var finding = Findings(Registration(Clock, factory)).Single();

        Assert.AreEqual(RDWebDiagnostics.UnmakeableServiceRegistration, finding.Code);
        Assert.AreEqual(DiagnosticSeverity.Warning, finding.Severity);
        Assert.AreEqual((File, FactoryRange), (finding.Document, finding.Range));
        StringAssert.Contains(finding.Message, named);
    }

    // what gives the service, what a declaration does not settle, and what is neither one text nor a class's name.
    [TestMethod]
    [DataRow("\"SystemClock\"")]
    [DataRow("\"systemclock\"")]
    [DataRow("SystemClock")]
    [DataRow("\"Factories.Clock\"")]
    [DataRow("\"Factories.Built\"")]
    [DataRow("\"Factories.Watch\"", DisplayName = "an IWatch may be a WallClock, which is an IClock")]
    [DataRow("\"Factories.Late\"", DisplayName = "As Object")]
    [DataRow("\"Factories.Loose\"", DisplayName = "As Variant")]
    [DataRow("\"Factories.Bare\"", DisplayName = "no type")]
    [DataRow("\"Factories.Foreign\"", DisplayName = "a type the program does not declare")]
    [DataRow("\"Factories.Shared\"", DisplayName = "a type of another project")]
    [DataRow("New FileAudit")]
    [DataRow("factory", DisplayName = "a variable")]
    public void ARegistrationThatMayProvideItsService_IsNotReported(string factory)
        => Assert.IsEmpty(Findings(Registration(Clock, factory)));

    [TestMethod]
    [DataRow("\"ICloc\"", "\"SystemClock\"", true, DisplayName = "misspelled: the class is not it")]
    [DataRow("\"Shop.IClock\"", "\"SystemClock\"", false, DisplayName = "its last part is the service")]
    [DataRow("\"SystemClock\"", "\"SystemClock\"", false, DisplayName = "a class for itself")]
    [DataRow("name", "\"FileAudit\"", false, DisplayName = "a variable: the service is not known")]
    [DataRow("name", "\"SystemClok\"", true, DisplayName = "a variable, and no class")]
    public void TheService_IsItsTextsLastPart_AndIsNotKnownOtherwise(string service, string factory, bool reported)
        => Assert.HasCount(reported ? 1 : 0, Findings(Registration(service, factory)));

    // AddSingleton is given an object, which its machines cannot be given: Cache has a variable of its own, and SystemClock none.
    [TestMethod]
    [DataRow("Cache", "AddSingleton", true)]
    [DataRow("New Cache", "AddSingleton", true)]
    [DataRow("New FileAudit", "AddSingleton", true, DisplayName = "a class that is not the service")]
    [DataRow("\"Cache\"", "AddSingleton", false, DisplayName = "text: each machine makes its own")]
    [DataRow("SystemClock", "AddSingleton", false)]
    [DataRow("New SystemClock", "AddSingleton", false)]
    [DataRow("Cache", "AddScoped", false, DisplayName = "its class is read")]
    public void AnObjectGivenToAddSingleton_IsReported_WhenItsClassHoldsState_OrIsNotTheService(string factory, string method, bool reported)
    {
        var findings = Findings(Program([], Registration(Clock, factory, $"services.{method}")),
            [.. Others(), ModuleDocument.Class("Cache").Predeclared().Implements("IClock").Variable("size")]);

        CollectionAssert.AreEqual(reported ? new[] { FactoryRange } : [], findings.Select(finding => finding.Range).ToArray());
    }

    // the host refuses a class named in text whose Create makes its object, a Function As the class or As an interface of it, and has no instance to run on.
    [TestMethod]
    [DataRow("SystemTimer", false, "\"SystemTimer\"", true, DisplayName = "Create As the class")]
    [DataRow("IClock", false, "\"SystemTimer\"", true, DisplayName = "Create As the service")]
    [DataRow("IWatch", false, "\"SystemTimer\"", true, DisplayName = "Create As another interface of the class")]
    [DataRow("String", false, "\"SystemTimer\"", false, DisplayName = "Create As another type: made with New")]
    [DataRow(null, false, "\"SystemTimer\"", false, DisplayName = "a Sub: made with New")]
    [DataRow("IClock", true, "\"SystemTimer\"", false, DisplayName = "a class with a default instance")]
    [DataRow("IClock", false, "New SystemTimer", false, DisplayName = "an object: Create is not called")]
    public void AClassWhoseCreateHasNoDefaultInstance_IsReported_WhenItIsNamedInText(string? returned, bool isPredeclared, string factory, bool reported)
    {
        var timer = ModuleDocument.Class("SystemTimer");
        timer = (isPredeclared ? timer.Predeclared() : timer).Implements("IClock").Implements("IWatch");
        timer = returned is null ? timer.Sub("Create") : timer.FunctionAs("Create", Returns(returned), []);

        var findings = Findings(Program([], Registration(Clock, factory, "services.AddSingleton")), [.. Others(), timer]);

        CollectionAssert.AreEqual(reported ? new[] { FactoryRange } : [], findings.Select(finding => finding.Range).ToArray());
        Assert.IsTrue(findings.All(finding => finding.Message.Contains("VB_PredeclaredId = True", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void APrivateFunction_IsNotOneThatARegistrationNames()
    {
        var factories = ModuleDocument.Standard("Factories").Build().Parse;
        var hidden = new MemberDeclarationNode(Id(), Line(1), [], "Clock", MemberKind.Function, AccessModifier.Private);
        var parse = factories with { SyntaxTree = factories.SyntaxTree! with { Children = [hidden] } };
        var context = new ProjectModulesAnalysisContext(new Uri("file:///c:/app/.rdproj"), new RDCoreProject(),
        [
            new ModuleAnalysisContext(File, Program([], Registration(Clock, "\"Factories.Clock\"")), null)
            {
                ModuleName = "Program", ModuleKind = ModuleType.StdModule,
            },
            new ModuleAnalysisContext(new Uri("file:///c:/app/Factories.bas"), parse, null) { ModuleName = "Factories", ModuleKind = ModuleType.StdModule },
        ]);

        Assert.AreEqual(FactoryRange, new ServiceRegistrationAnalyzer().Analyze(context).Single().Range);
    }

    // AddScoped IClock, "SystemClock".
    [TestMethod]
    public void AServiceNamedByItsClass_IsReportedAtTheFirstArgument_WithTheTextToWrite()
    {
        var finding = Findings(Registration("IClock", "\"SystemClock\"")).Single();

        Assert.AreEqual((RDWebDiagnostics.UnmakeableServiceRegistration, DiagnosticSeverity.Warning, ServiceRange),
            (finding.Code, finding.Severity, finding.Range));
        StringAssert.Contains(finding.Message, "\"IClock\"");
    }

    // a name that something nearer than the class has is that thing's: it may hold a text.
    [TestMethod]
    [DataRow("a local variable")]
    [DataRow("a parameter")]
    [DataRow("a variable of the module")]
    [DataRow("a function of another module")]
    [DataRow("no class of the program")]
    public void AServiceNamedByAnythingElse_IsNotReported(string named)
    {
        var registration = Registration("IClock", "\"SystemClock\"");
        var findings = named switch
        {
            "a local variable" => Findings(Variable("IClock", "String"), registration),
            "a parameter" => Findings(Parameter("IClock", "String", null), registration),
            "a variable of the module" => Findings(Program([Variable("IClock", "String")], registration)),
            "a function of another module" => Findings(Program([], registration), [.. Others(), ModuleDocument.Standard("Names").Function("IClock")]),
            _ => Findings(Registration("clockName", "\"SystemClock\"")),
        };

        Assert.IsEmpty(findings);
    }

    [TestMethod]
    [DataRow("AddTransient")]
    [DataRow("AddSingleton")]
    [DataRow("the builder's Services")]
    [DataRow("With services")]
    [DataRow("With builder.Services")]
    [DataRow("Call")]
    [DataRow("named arguments")]
    [DataRow("a local variable declared As ServiceCollection")]
    [DataRow("a name its procedure does not declare")]
    public void ARegistration_IsKnownByItsName_HoweverItIsWritten(string written)
    {
        const string Missing = "\"SystemClok\"";
        var findings = written switch
        {
            "AddTransient" or "AddSingleton" => Findings(Registration(Clock, Missing, $"services.{written}")),
            "the builder's Services" => Findings(Registration(Clock, Missing, "builder.Services.AddScoped")),
            "With services" => Findings(With("services", Registration(Clock, Missing, ".AddScoped"))),
            "With builder.Services" => Findings(With("builder.Services", Registration(Clock, Missing, ".AddScoped"))),
            "Call" => Findings(new CallStatementNode(Id(), Line(6), new IndexExpressionNode(Id(), Line(6), Expression("services.AddScoped")!,
                [Argument(Clock, ServiceRange), Argument(Missing, FactoryRange)]), [], true)),
            "named arguments" => Findings(Call("services.AddScoped",
                new NamedArgumentNode(Id(), Line(6), "Factory", Argument(Missing, FactoryRange)),
                new NamedArgumentNode(Id(), Line(6), "Name", Argument(Clock, ServiceRange)))),
            "a local variable declared As ServiceCollection" => Findings(Variable("made", "ServiceCollection"), Registration(Clock, Missing, "made.AddScoped")),
            _ => Findings(Registration(Clock, Missing, "made.AddScoped")),
        };

        Assert.AreEqual(FactoryRange, findings.Single().Range);
    }

    // a call that may be one of something else is left alone: a warning may be missing, and is never wrong.
    [TestMethod]
    [DataRow("the program has an AddScoped of its own")]
    [DataRow("a local variable of another type")]
    [DataRow("a parameter of another type")]
    [DataRow("one argument")]
    [DataRow("three arguments")]
    [DataRow("no object")]
    [DataRow("another member")]
    public void ACallThatMayBeSomethingElses_IsNotReported(string written)
    {
        const string Missing = "\"SystemClok\"";
        var onMade = Registration(Clock, Missing, "made.AddScoped");
        var findings = written switch
        {
            "the program has an AddScoped of its own" => Findings(Program([], Registration(Clock, Missing)),
                [.. Others(), ModuleDocument.Class("Registry").Sub("AddScoped")]),
            "a local variable of another type" => Findings(Variable("made", "Registry"), onMade),
            "a parameter of another type" => Findings(Parameter("made", "Registry", null), onMade),
            "one argument" => Findings(Call("services.AddScoped", Argument(Missing, FactoryRange))),
            "three arguments" => Findings(Call("services.AddScoped", Argument(Clock, ServiceRange), Argument(Missing, FactoryRange), Name("scope"))),
            "no object" => Findings(Registration(Clock, Missing, "AddScoped")),
            _ => Findings(Registration(Clock, Missing, "services.AddPolicy")),
        };

        Assert.IsEmpty(findings);
    }

    [TestMethod]
    public void AProjectWithASyntaxError_IsNotReported()
    {
        var program = Program([], Registration(Clock, "\"SystemClok\""));

        Assert.HasCount(1, Findings(program), "premise: it is reported without the error");
        Assert.IsEmpty(Findings(program with { SyntaxErrors = [new VBSyntaxErrorInfo(1, Line(12), "Syntax error", string.Empty)] }));
    }

    // #If on line 5, its branch the lines 6 and 7: the branch may be one the program does not have.
    [TestMethod]
    public void ARegistrationInABranchOfAnIfDirective_IsNotReported()
    {
        var block = new PrecompilerIfBlockStatementNode(Id(), At(new SourceRange(5, 0, 8, 7)),
        [
            new PrecompilerInlineIfStatementNode(Id(), Line(5), []),
            new PrecompilerTriviaNode(Id(), At(new SourceRange(6, 0, 8, 0)), [], string.Empty),
        ]);

        Assert.IsEmpty(Findings(Program([], Registration(Clock, "\"SystemClok\"")) with
        {
            PrecompilerTrivia = [new PrecompilerTriviaNode(Id(), At(new SourceRange(0, 0, 20, 0)), [block], string.Empty)],
        }));
    }

    // the modules of the other project are not read: a name, or an AddScoped, may be one of theirs.
    [TestMethod]
    [DataRow("\"SystemClok\"", true, false)]
    [DataRow("\"FileAudit\"", true, false, DisplayName = "a class of the program that is not the service")]
    [DataRow("\"SystemClok\"", false, true, DisplayName = "a reference to a library")]
    public void AProjectThatReferencesAnother_IsNotReported(string factory, bool isProject, bool reported)
        => Assert.HasCount(reported ? 1 : 0, Findings(Program([], Registration(Clock, factory)), null,
            new RDCoreReference { Name = "Shop", IsProject = isProject }));
}
