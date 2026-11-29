using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.AST.Statements;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Values.Abstract;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.Web.Diagnostics;

namespace RDCore.Web.Tests.Diagnostics;

/// <summary>
/// <c>RDW00007</c> (<see cref="StatusCodeOutOfRangeAnalyzer"/>): a literal code outside 100 to 599 given to <c>Results.Status</c>. The parses are built as
/// the parser builds <c>Set State = RDWeb.Results.Status(404, "No order 7.")</c>: an index expression whose callee is the member access, and whose
/// arguments are the literals, or a named argument's value.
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

    private static AnalyzerFinding[] Findings(string callee, params ExpressionNode[] arguments)
        => [.. new StatusCodeOutOfRangeAnalyzer().Analyze(new ModuleAnalysisContext(File, Returning(new IndexExpressionNode(Id(), Line(6),
            Callee(callee), [.. arguments])), null))];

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
        => Assert.HasCount(reported ? 1 : 0, Findings("Results.Status", Code(new VBLongValue(code))));

    [TestMethod]
    public void ACodeGivenByName_IsTheCode_WhereverItIsWritten()
        => Assert.HasCount(1, Findings("Results.Status", new NamedArgumentNode(Id(), Line(6), "message", Message()),
            new NamedArgumentNode(Id(), Line(6), "Code", Code(new VBIntegerValue(600)))));

    [TestMethod]
    public void ACodeGivenByVal_IsTheCode()
        => Assert.HasCount(1, Findings("Results.Status", new ByValArgumentExpressionNode(Id(), Line(6), Code(new VBIntegerValue(99)))));

    // an unqualified Status may be the project's own procedure; another module's Status is not the library's.
    [TestMethod]
    [DataRow("Status")]
    [DataRow("Orders.Status")]
    [DataRow("Other.Results.Status")]
    [DataRow("Results.Ok")]
    public void ACallOfAnotherProcedure_IsNotRead(string callee)
        => Assert.IsEmpty(Findings(callee, Code(new VBIntegerValue(42))));

    [TestMethod]
    public void ACodeThatIsNotALiteral_IsNotRead()
        => Assert.IsEmpty(Findings("Results.Status", Name("code")));
}
