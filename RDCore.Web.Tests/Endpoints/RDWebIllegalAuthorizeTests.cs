using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.SDK.Workspace;
using RDCore.Web.Diagnostics;
using RDCore.Web.Endpoints;
using RDCore.Web.Hosting;
using System.Globalization;

namespace RDCore.Web.Tests.Endpoints;

/// <summary>
/// An illegal <c>'@Authorize</c> (<see cref="RDWebIllegalAuthorize"/>) is asked for twice, of the editor (<c>RDW00009</c>,
/// <see cref="IllegalAuthorizeAnalyzer"/>) and of the host's startup (<see cref="RDWebEndpointReader"/>). The parses are built as the parser builds them:
/// each annotation inside the comment line that holds it, its name as it is written, and an argument left out before a written one a node of its own.
/// </summary>
[TestClass]
public sealed class RDWebIllegalAuthorizeTests
{
    private static readonly Uri File = new("file:///c:/app/Orders.bas");
    private static int _next;

    private static SyntaxNodeId Id() => new(File.ToString(), [Interlocked.Increment(ref _next)]);

    private static SourceLocation Lines(int first, int last) => new() { Uri = File, Range = new SourceRange(first, 0, last, 40) };

    // an annotation in its comment. Its arguments are strings, separated by a bar, a question mark for one left out; none when they are null.
    private static SyntaxNode[] Annotated(int line, string name, string? arguments = null, params string[] namedInLeftover)
        => [new CommentTriviaNode(Id(), Lines(line, line), $"'@{name}"),
            new AnnotationTriviaNode(Id(), Lines(line, line), name, [.. (arguments?.Split('|') ?? []).Select(argument => (SyntaxNode)(argument == "?"
                ? new MissingArgumentNode(Id(), Lines(line, line))
                : new LiteralExpressionNode(Id(), Lines(line, line), new VBStringValue(argument))))])
            {
                Leftover = namedInLeftover.Length == 0 ? null : LeftoverOf(line, namedInLeftover),
            }];

    private static AnnotationLeftover LeftoverOf(int line, params string[] names) => new(new SourceRange(line, 41, line, 60)) { Names = [.. names] };

    private static MemberDeclarationNode Procedure(string name, int first, int last, AccessModifier access = AccessModifier.Public)
        => new(Id(), Lines(first, last), [], name, MemberKind.Function, access);

    // 0 '@Controller; 1 to 3; 4 '@HttpGet; 5-7 First; 8 and 9; 10 '@HttpGet; 11-13 Second; 14 to 16; 17-18 Helper, which is private; 19 and 20.
    private static RDCoreDocument Module(bool isController, params SyntaxNode[] written)
        => new(File, new ModuleParseResult
        {
            SyntaxTree = new ModuleNode(Id(), Lines(0, 20),
                [Procedure("First", 5, 7), Procedure("Second", 11, 13), Procedure("Helper", 17, 18, AccessModifier.Private)]),
            Trivia = [.. (isController ? Annotated(0, RDWebAnnotations.Controller, "api") : []), .. Annotated(4, RDWebAnnotations.HttpGet, "first"),
                .. Annotated(10, RDWebAnnotations.HttpGet, "second"), .. written],
        });

    // a file of two blocks. 0 to 2 the file's own; 3 '@Controller; 4 the header of Billing; 5; 6 '@HttpGet; 7-8 List; 9 its end; 10 the header of Other,
    // which is no controller; 11; 12-13 Bye; 14 its end. own is the code of the file's own module.
    private static RDCoreDocument Blocks(SyntaxNode[] own, params SyntaxNode[] written)
    {
        static BlockModule Block(string name, int header, int end, SyntaxNode child) => new(name, ModuleType.StdModule, RDCoreDocument.BlockUri(File, name),
            new SourceRange(header, 0, end, 10), new ModuleNode(Id(), Lines(header + 1, end), [child]));
        static BlockBoundaryTriviaNode Boundary(int line, bool isEnd) => new(Id(), Lines(line, line), FileBlockKind.Module, isEnd, "Module");

        return new(File, new ModuleParseResult
        {
            SyntaxTree = new ModuleNode(Id(), Lines(0, 14), [.. own]),
            Trivia = [.. Annotated(3, RDWebAnnotations.Controller, "api"), Boundary(4, false), .. Annotated(6, RDWebAnnotations.HttpGet, "list"),
                Boundary(9, true), Boundary(10, false), Boundary(14, true), .. written],
            BlockModules = [Block("Billing", 4, 9, Procedure("List", 7, 8)), Block("Other", 10, 14, Procedure("Bye", 12, 13))],
        });
    }

    // what the editor says: each finding, where it is and its message.
    private static string Editor(RDCoreDocument document)
        => string.Join("; ", new IllegalAuthorizeAnalyzer().Analyze(new ModuleAnalysisContext(document.File, document.Parse, null))
            .Select(finding => $"{finding.Code} {finding.Severity} {TextOf(finding.Range)} {finding.Message}"));

    private static string Finding(SourceRange range, string message)
        => $"{RDWebDiagnostics.IllegalAuthorize} {DiagnosticSeverity.Error} {TextOf(range)} {message}";

    private static string TextOf(SourceRange range) => $"{range.Start.Line}:{range.Start.Character}-{range.End.Line}:{range.End.Character}";

    // what the host does: the startup error, or each endpoint it serves with its policies, each between brackets.
    private static string Startup(RDCoreDocument document)
    {
        try
        {
            return string.Join(", ", RDWebEndpointReader.Read(new ScriptedProgram(() => throw new AssertFailedException("no machine"), [document]))
                .Select(endpoint => endpoint.ProcedureName + string.Concat(endpoint.AuthorizePolicies.Select(policy => $"[{policy}]"))));
        }
        catch (RDWebStartupException exception)
        {
            return exception.Message;
        }
    }

    private static string Format(string format, params object[] arguments) => string.Format(CultureInfo.CurrentUICulture, format, arguments);

    // the message of a reason, by the name of its resource.
    private static string Message(string reason, string annotation)
        => Format((string)typeof(RDWebResources).GetProperty(reason)!.GetValue(null)!, annotation);

    private static string Refused(string module, int line, string message) => Format(RDWebResources.Startup_IllegalAuthorize, module, line + 1, message);

    private const string PolicyLeftOut = nameof(RDWebResources.IllegalAuthorize_PolicyLeftOut);
    private const string MalformedName = nameof(RDWebResources.IllegalAuthorize_MalformedName);
    private const string Unattached = nameof(RDWebResources.IllegalAuthorize_Unattached);
    private const string Named = nameof(RDWebResources.IllegalAuthorize_Named);

    [TestMethod]
    [DataRow("Authorize", "?|Admins", 1, PolicyLeftOut, DisplayName = "no policy, then an argument, on the module")]
    [DataRow("Authorize", "?|Admins", 9, PolicyLeftOut, DisplayName = "no policy, then an argument, on a procedure")]
    [DataRow("Authorize", "|Admins", 9, PolicyLeftOut, DisplayName = "an empty policy, then an argument")]
    [DataRow("Authorize", " |Admins", 9, PolicyLeftOut, DisplayName = "a policy of a blank, then an argument")]
    [DataRow("Authorize$", null, 1, MalformedName, DisplayName = "a type character, on the module")]
    [DataRow("Authorize$", "Admins", 9, MalformedName, DisplayName = "a type character and a policy, on a procedure")]
    [DataRow("[Authorize]", null, 9, MalformedName, DisplayName = "brackets")]
    [DataRow("[authorize]", null, 9, MalformedName, DisplayName = "brackets, in another case")]
    [DataRow("[Authorize]", null, 8, MalformedName, DisplayName = "brackets, with a blank line under it")]
    [DataRow("Authorize", "Admins", 8, Unattached, DisplayName = "a blank line under it, above the second procedure")]
    [DataRow("Authorize", "Admins", 12, Unattached, DisplayName = "in a procedure's body")]
    [DataRow("Authorize", "Admins", 20, Unattached, DisplayName = "after the last procedure")]
    public void AnIllegalAuthorize_IsAnErrorInTheEditor_AndRefusesTheStart(string name, string? arguments, int line, string reason)
    {
        var document = Module(isController: true, Annotated(line, name, arguments));

        Assert.AreEqual(Finding(Lines(line, line).Range, Message(reason, name)), Editor(document));
        Assert.AreEqual(Refused("Orders", line, Message(reason, name)), Startup(document));
    }

    [TestMethod]
    public void EachTypeCharacter_MakesTheNameMalformed_InBracketsToo()
    {
        foreach (var name in "%&^!#@$".SelectMany(character => new[] { $"Authorize{character}", $"[Authorize]{character}" }))
        {
            Assert.AreEqual(Refused("Orders", 9, Message(MalformedName, name)), Startup(Module(isController: true, Annotated(9, name))));
        }
    }

    [TestMethod]
    [DataRow("Authorize", null, 9, "First, Second[]", DisplayName = "no argument")]
    [DataRow("Authorize", "", 9, "First, Second[]", DisplayName = "an empty policy")]
    [DataRow("Authorize", "Admins|Editors", 9, "First, Second[Admins]", DisplayName = "an argument after the policy")]
    [DataRow("authorize", "Admins", 9, "First, Second[Admins]", DisplayName = "in lowercase")]
    [DataRow("AUTHORIZE", "Admins", 9, "First, Second[Admins]", DisplayName = "in uppercase")]
    [DataRow("Authorize", "Admins", 2, "First[Admins], Second[Admins]", DisplayName = "a blank line under it, above the first procedure")]
    [DataRow("Authorize", "Admins", 16, "First, Second", DisplayName = "above a private procedure")]
    public void ALegalAuthorize_ProtectsWhatItIsWrittenOn_AndIsNotReported(string name, string? arguments, int line, string served)
    {
        var document = Module(isController: true, Annotated(line, name, arguments));

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual(served, Startup(document));
    }

    // an annotation of another name is an annotation nobody declares, whatever it looks like: it protects nothing, and is no error of RDWeb's.
    [TestMethod]
    [DataRow("Autorize")]
    [DataRow("Authorise")]
    [DataRow("Authorized")]
    [DataRow("Autorize$")]
    public void AnAnnotationOfAnotherName_IsNoAuthorize_AndIsNotReported(string name)
    {
        var document = Module(isController: true, Annotated(9, name));

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual("First, Second", Startup(document));
    }

    [TestMethod]
    public void OfTwoAuthorizesWrittenAlike_OnlyTheUnattachedOneIsIllegal()
    {
        var document = Module(isController: true, [.. Annotated(3, RDWebAnnotations.Authorize), .. Annotated(8, RDWebAnnotations.Authorize)]);

        var message = Message(Unattached, RDWebAnnotations.Authorize);
        Assert.AreEqual(Finding(Lines(8, 8).Range, message), Editor(document));
        Assert.AreEqual(Refused("Orders", 8, message), Startup(document));
    }

    [TestMethod]
    [DataRow("Authorize", "?|Admins", 9)]
    [DataRow("Authorize$", null, 9)]
    [DataRow("Authorize", null, 8)]
    public void InAModuleThatServesNoEndpoint_NoAuthorizeIsIllegal(string name, string? arguments, int line)
    {
        var document = Module(isController: false, [.. Annotated(line, name, arguments), .. Annotated(20, "Folder", "Web", "Authorize")]);

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual(string.Empty, Startup(document));
    }

    // the startup refuses the text of these too, as it does any annotation of RDWeb's that text names (RDWebEndpointReaderTests).
    [TestMethod]
    [DataRow("Description", 8, "Authorize", true, DisplayName = "attached to nothing")]
    [DataRow("KeptMachine", 9, "param,authorize", true, DisplayName = "a module's annotation above a procedure, and the second name, in another case")]
    [DataRow("Description", 9, "AllowAnonymous,Authorise", false, DisplayName = "other names")]
    public void TextThatNamesAuthorize_IsAnErrorInTheEditor_AtTheText(string name, int line, string names, bool isReported)
    {
        var document = Module(isController: true, Annotated(line, name, "game", names.Split(',')));

        Assert.AreEqual(isReported ? Finding(LeftoverOf(line).Range, Message(Named, name)) : string.Empty, Editor(document));
    }

    // '@Description "x" @Todo needs @Authorize: the text left over is the line's, so the parser gives it to both annotations.
    [TestMethod]
    public void TextAfterTwoAnnotationsOfALine_IsReportedOnce()
    {
        var document = Module(isController: true, [.. Annotated(9, "Description", "x", "Authorize"), .. Annotated(9, "Todo", null, "Authorize")]);

        Assert.AreEqual(Finding(LeftoverOf(9).Range, Message(Named, "Description")), Editor(document));
    }

    // what is written on a block's header line, or above it with a blank line between, is the file's own module's, and leaves the block's endpoint open.
    [TestMethod]
    [DataRow("Authorize", 1, false, Unattached, DisplayName = "above the header, a blank line between")]
    [DataRow("Authorize", 4, false, Unattached, DisplayName = "on the header line")]
    [DataRow("Authorize$", 1, false, MalformedName, DisplayName = "malformed, above the header")]
    [DataRow("Folder", 1, true, Named, DisplayName = "named in text above the header")]
    [DataRow("Folder", 4, true, Named, DisplayName = "named in text on the header line")]
    [DataRow("Authorize$", 5, false, MalformedName, DisplayName = "malformed, in the block")]
    public void InAFileOfBlocks_AnAuthorizeThatMissesItsBlock_IsAnError_ThatNamesTheBlock(string name, int line, bool namesAuthorize, string reason)
    {
        var document = Blocks([], Annotated(line, name, "Admins", namesAuthorize ? new[] { "Authorize" } : []));

        var message = Message(reason, name);
        var range = namesAuthorize ? LeftoverOf(line).Range : Lines(line, line).Range;
        Assert.AreEqual(Finding(range, message), Editor(document));
        Assert.AreEqual(Refused("Billing", line, message), Startup(document));
    }

    [TestMethod]
    [DataRow("Authorize", 2, "List[Admins]", DisplayName = "directly above the header")]
    [DataRow("Authorize", 5, "List[Admins]", DisplayName = "on the block's procedure")]
    [DataRow("Authorize", 10, "List", DisplayName = "on the header line of a block that serves no endpoint")]
    [DataRow("Authorize$", 11, "List", DisplayName = "malformed, in a block that serves no endpoint")]
    public void InAFileOfBlocks_AnAuthorizeOfABlock_OrOfOneThatServesNoEndpoint_IsNoError(string name, int line, string served)
    {
        var document = Blocks([], Annotated(line, name, "Admins"));

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual(served, Startup(document));
    }

    // an '@Authorize on line 1 with code of the file's own module between it and the header is not above the header.
    [TestMethod]
    [DataRow("a variable", false, DisplayName = "a variable under it")]
    [DataRow("a procedure", false, DisplayName = "in a procedure of the file's own")]
    [DataRow("a script", false, DisplayName = "a statement of a script under it")]
    [DataRow("a script before", true, DisplayName = "the statements of a script above it and after the blocks")]
    public void InAFileOfBlocks_AnAuthorizeAboveCodeOfTheFilesOwn_IsNotTheHeaders(string code, bool isIllegal)
    {
        SyntaxNode Variable(int line) => new VariableDeclarationNode(Id(), Lines(line, line), "db", []);

        // a script's procedure runs from its first statement to its last, across the blocks.
        SyntaxNode Script(params int[] lines) => new MemberDeclarationNode(Id(), Lines(lines[0], lines[^1]), [.. lines.Select(Variable)],
            ProgramEntryPoint.ScriptName, MemberKind.Procedure, AccessModifier.Public);
        SyntaxNode own = code switch
        {
            "a variable" => Variable(2),
            "a procedure" => Procedure("Own", 0, 2),
            "a script" => Script(0, 2, 15),
            _ => Script(0, 15),
        };
        var document = Blocks([own], Annotated(1, RDWebAnnotations.Authorize));

        var message = Message(Unattached, RDWebAnnotations.Authorize);
        Assert.AreEqual(isIllegal ? Finding(Lines(1, 1).Range, message) : string.Empty, Editor(document));
        Assert.AreEqual(isIllegal ? Refused("Billing", 1, message) : "List", Startup(document));
    }
}
