using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.Web.Diagnostics;
using RDCore.Web.Endpoints;

namespace RDCore.Web.Tests.Diagnostics;

/// <summary>
/// <c>RDW00008</c> (<see cref="MalformedKeptMachineKeyAnalyzer"/>): a <c>'@KeptMachine</c> whose key is left out or written as a number, or that text
/// follows with no colon, reported as an error; one whose key is a string or a name is not. The parses are built as the parser builds them: each annotation inside the comment line that holds it.
/// </summary>
[TestClass]
public sealed class MalformedKeptMachineKeyTests
{
    private static readonly Uri File = new("file:///c:/app/Games.bas");
    private static int _next;

    private static SyntaxNodeId Id() => new(File.ToString(), [Interlocked.Increment(ref _next)]);

    private static SourceLocation Line(int line, int start = 0, int end = 40)
        => new() { Uri = File, Range = new SourceRange(line, start, line, end) };

    // line 0 '@Controller("api/games/{game}"), line 1 '@KeptMachine with the arguments given (none for null), from column 14; line 3 a Function.
    private static ModuleParseResult Games(ExpressionNode? key, ExpressionNode? more = null, AnnotationLeftover? leftover = null)
    {
        SyntaxNode[] trivia =
        [
            new CommentTriviaNode(Id(), Line(0), "'@Controller"),
            new AnnotationTriviaNode(Id(), Line(0), RDWebAnnotations.Controller,
                [new LiteralExpressionNode(Id(), Line(0), new VBStringValue("api/games/{game}"))]),
            new CommentTriviaNode(Id(), Line(1), "'@KeptMachine"),
            new AnnotationTriviaNode(Id(), Line(1), RDWebAnnotations.KeptMachine, [.. new[] { key, more }.OfType<ExpressionNode>()]) { Leftover = leftover },
        ];
        return new()
        {
            SyntaxTree = new ModuleNode(Id(), new SourceLocation { Uri = File, Range = new SourceRange(0, 0, 5, 0) },
                [new MemberDeclarationNode(Id(), Line(3), [], "Start", MemberKind.Function, AccessModifier.Public)]),
            Trivia = [.. trivia],
        };
    }

    private static AnalyzerFinding[] Findings(ModuleParseResult parse)
        => [.. new MalformedKeptMachineKeyAnalyzer().Analyze(new ModuleAnalysisContext(File, parse, null))];

    private static string Text(SourceRange range) => $"{range.Start.Line}:{range.Start.Character}-{range.End.Line}:{range.End.Character}";

    [TestMethod]
    [DataRow("left out", "1:0-1:40", DisplayName = "at the annotation")]
    [DataRow("a number", "1:14-1:20", DisplayName = "at the argument")]
    public void AKeyLeftOutOrWrittenAsANumber_IsReportedAsAnError(string key, string at)
    {
        var parse = Games(key == "left out" ? null : new LiteralExpressionNode(Id(), Line(1, 14, 20), new VBLongValue(42)));

        var finding = Findings(parse).Single();

        Assert.AreEqual(RDWebDiagnostics.MalformedKeptMachineKey, finding.Code);
        Assert.AreEqual(DiagnosticSeverity.Error, finding.Severity);
        Assert.AreEqual(at, Text(finding.Range));
    }

    // '@KeptMachine game one per game.
    [TestMethod]
    public void TextAfterTheKey_WithNoColon_IsReportedAsAnError_AtTheText()
    {
        var text = new SourceRange(1, 19, 1, 31);
        var parse = Games(new SimpleNameExpressionNode(Id(), Line(1, 14, 18), "game"), leftover: new AnnotationLeftover(text));

        var finding = Findings(parse).Single();

        Assert.AreEqual(RDWebDiagnostics.MalformedKeptMachineKey, finding.Code);
        Assert.AreEqual(DiagnosticSeverity.Error, finding.Severity);
        Assert.AreEqual(Text(text), Text(finding.Range));
    }

    // a colon would make a comment of the annotation that the text names: the message of that text says to write the annotation on its own line, and
    // the message of a key left out is the same as without any text.
    [TestMethod]
    [DataRow("", nameof(RDWebResources.MalformedKeptMachineKey_Message))]
    [DataRow("Authorize", nameof(RDWebResources.MalformedKeptMachineKey_NamesAnnotation))]
    [DataRow("Folder", nameof(RDWebResources.MalformedKeptMachineKey_NamesAnnotation))]
    public void TheMessage_SaysToWriteAColon_ExceptAtTextThatNamesAnAnnotation(string named, string atTheText)
    {
        var leftover = new AnnotationLeftover(new SourceRange(1, 19, 1, 31)) { Names = [.. named.Split(',', StringSplitOptions.RemoveEmptyEntries)] };

        var messages = Findings(Games(key: null, leftover: leftover)).ToDictionary(finding => finding.Range.Start.Character, finding => finding.Message);

        Assert.AreEqual((string)typeof(RDWebResources).GetProperty(atTheText)!.GetValue(null)!, messages[19]);
        Assert.AreEqual(RDWebResources.MalformedKeptMachineKey_Message, messages[0], "at the annotation, whose key is left out");
    }

    [TestMethod]
    [DataRow("a string")]
    [DataRow("a name")]
    [DataRow("a string and one more")]
    public void AKeyWrittenAsAStringOrAName_IsNotReported_NorAnArgumentPastIt(string key)
    {
        var parse = Games(key == "a name"
            ? new SimpleNameExpressionNode(Id(), Line(1, 14, 18), "game")
            : new LiteralExpressionNode(Id(), Line(1, 14, 20), new VBStringValue("game")),
            key == "a string and one more" ? new LiteralExpressionNode(Id(), Line(1, 22, 25), new VBStringValue("x")) : null);

        Assert.IsEmpty(Findings(parse));
    }
}
