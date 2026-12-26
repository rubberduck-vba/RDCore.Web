using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.AST.Statements;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Symbols.Abstract;
using RDCore.SDK.Model.Values.Abstract;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Semantics;
using RDCore.SDK.Semantics.Flags;
using RDCore.Web.Diagnostics;
using System.Collections.Immutable;
using ExpressionClassification = RDCore.SDK.Semantics.ExpressionClassification;

namespace RDCore.Web.Tests.Diagnostics;

/// <summary>
/// <c>RDW00007</c> (<see cref="StatusCodeOutOfRangeAnalyzer"/>): a literal code outside 100 to 599 given to <c>Results.Status</c>. The parses are built as
/// the parser builds <c>Set State = RDWeb.Results.Status(404, "No order 7.")</c>: an index expression whose callee is the member access, and whose
/// arguments are the literals, or a named argument's value. The host's fact of the call says whether it is bound to a library.
/// </summary>
[TestClass]
public sealed class StatusCodeOutOfRangeTests
{
    private static readonly Uri File = new("file:///c:/app/OrdersController.cls");
    private static readonly SourceRange CodeRange = new(6, 40, 6, 43);
    private static int _next;

    private static SyntaxNodeId Id() => new(File.ToString(), [Interlocked.Increment(ref _next)]);

    private static SourceLocation At(SourceRange range) => new() { Uri = File, Range = range };

    private static SourceLocation Line(int line) => At(new SourceRange(line, 0, line, 60));

    private static SimpleNameExpressionNode Name(string name) => new(Id(), Line(6), name, null!, false);

    // the callee as it is written: "Status", "Results.Status", "RDWeb.Results.Status".
    private static ExpressionNode Callee(string written)
    {
        var parts = written.Split('.');
        ExpressionNode callee = Name(parts[0]);
        foreach (var part in parts.Skip(1))
        {
            callee = new MemberAccessExpressionNode(Id(), Line(6), callee, Name(part));
        }

        return callee;
    }

    private static LiteralExpressionNode Code(VBTypedValue value) => new(Id(), At(CodeRange), value);

    private static LiteralExpressionNode Message() => new(Id(), Line(6), new VBStringValue("No order 7."));

    // a function whose body returns the call.
    private static ModuleParseResult Returning(IndexExpressionNode call)
    {
        var assignment = new AssignmentStatementNode(Id(), Line(6), AssignmentKind.Set, Name("State"), call);
        var function = new MemberDeclarationNode(Id(), At(new SourceRange(5, 0, 7, 12)), [assignment], "State", MemberKind.Function, AccessModifier.Public);
        return new() { SyntaxTree = new ModuleNode(Id(), At(new SourceRange(0, 0, 10, 0)), [function]) };
    }

    private static IndexExpressionNode Call(string callee, params ExpressionNode[] arguments) => new(Id(), Line(6), Callee(callee), [.. arguments]);

    // without the host's facts of the module.
    private static AnalyzerFinding[] Findings(string callee, params ExpressionNode[] arguments) => FindingsOf(Call(callee, arguments), semantics: null);

    private static AnalyzerFinding[] FindingsOf(IndexExpressionNode call, ModuleSemanticsDto? semantics)
        => [.. new StatusCodeOutOfRangeAnalyzer().Analyze(new ModuleAnalysisContext(File, Returning(call), semantics))];

    // the module's facts, where the call is bound to a function of a library, or to one of the program.
    private static ModuleSemanticsDto Bound(IndexExpressionNode call, bool toALibrary)
    {
        var flags = ValueExpressionSemanticFlags.ProcedureCall | (toALibrary ? ValueExpressionSemanticFlags.BoundToLibrary : 0);
        var fact = new ExpressionFact(call.Identity, call.SourceLocation, null, ExpressionClassification.Value,
            new SemanticId(new Uri("file:///c:/app/#Results.Status")), flags);
        return ModuleSemanticsDto.From(new ModuleSemanticModel(File, [],
        [
            new ProcedureSemanticModel(new SemanticId(new UriBuilder(File) { Fragment = "OrdersController.State" }.Uri), [])
            {
                Expressions = ImmutableDictionary<SyntaxNodeId, ExpressionFact>.Empty.Add(call.Identity, fact),
            },
        ]));
    }

    [TestMethod]
    public void ACodeThatIsNotAnHttpStatusCode_IsReportedAsAnError_AtTheCode()
    {
        var finding = Findings("RDWeb.Results.Status", Code(new VBIntegerValue(42)), Message()).Single();

        Assert.AreEqual(RDWebDiagnostics.StatusCodeOutOfRange, finding.Code);
        Assert.AreEqual(DiagnosticSeverity.Error, finding.Severity);
        Assert.AreEqual(CodeRange, finding.Range);
        StringAssert.Contains(finding.Message, "42");
    }

    [TestMethod]
    [DataRow(StatusCodeOutOfRangeAnalyzer.LeastCode - 1, true)]
    [DataRow(StatusCodeOutOfRangeAnalyzer.LeastCode, false)]
    [DataRow(StatusCodeOutOfRangeAnalyzer.GreatestCode, false)]
    [DataRow(StatusCodeOutOfRangeAnalyzer.GreatestCode + 1, true)]
    [DataRow(4040, true)]
    public void ACode_IsReported_OnlyOutsideTheHttpStatusCodes(int code, bool reported)
        => Assert.HasCount(reported ? 1 : 0, Findings("RDWeb.Results.Status", Code(new VBLongValue(code))));

    // the program may have a module named Results of its own, whose Status takes any number: only the host's fact of the call says whose it is.
    [TestMethod]
    public void ACallWrittenWithoutTheLibrarysName_IsReported_OnlyWhenItIsBoundToALibrary()
    {
        var call = Call("Results.Status", Code(new VBIntegerValue(42)));

        Assert.HasCount(1, FindingsOf(call, Bound(call, toALibrary: true)), "the library's");
        Assert.IsEmpty(FindingsOf(call, Bound(call, toALibrary: false)), "the program's own");
        Assert.IsEmpty(FindingsOf(call, semantics: null), "not known");
    }

    [TestMethod]
    public void ACodeGivenByName_IsTheCode_WhereverItIsWritten()
        => Assert.HasCount(1, Findings("RDWeb.Results.Status", new NamedArgumentNode(Id(), Line(6), "message", Message()),
            new NamedArgumentNode(Id(), Line(6), "Code", Code(new VBIntegerValue(600)))));

    [TestMethod]
    public void ACodeGivenByVal_IsTheCode()
        => Assert.HasCount(1, Findings("RDWeb.Results.Status", new ByValArgumentExpressionNode(Id(), Line(6), Code(new VBIntegerValue(99)))));

    // an unqualified Status may be the project's own procedure; another module's Status is not the library's.
    [TestMethod]
    [DataRow("Status")]
    [DataRow("Orders.Status")]
    [DataRow("Other.Results.Status")]
    [DataRow("Results.Ok")]
    public void ACallOfAnotherProcedure_IsNotRead(string callee)
    {
        var call = Call(callee, Code(new VBIntegerValue(42)));

        Assert.IsEmpty(FindingsOf(call, Bound(call, toALibrary: true)));
    }

    [TestMethod]
    public void ACodeThatIsNotALiteral_IsNotRead()
        => Assert.IsEmpty(Findings("RDWeb.Results.Status", Name("code")));
}
