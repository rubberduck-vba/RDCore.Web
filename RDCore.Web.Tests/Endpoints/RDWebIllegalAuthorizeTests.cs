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
/// <see cref="IllegalAuthorizeAnalyzer"/>, <see cref="IllegalAuthorizeInFileOfBlocksAnalyzer"/>) and of the host's startup
/// (<see cref="RDWebEndpointReader"/>). The parses are built as the parser builds them: each annotation inside the comment line that holds it, its name as it
/// is written, and an argument left out before a written one a node of its own.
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
    private static RDCoreDocument Module(bool isController, params SyntaxNode[] written) => Module(isController, declared: [], written);

    // the same, with what is declared before the first procedure.
    private static RDCoreDocument Module(bool isController, SyntaxNode[] declared, SyntaxNode[] written)
        => new(File, new ModuleParseResult
        {
            SyntaxTree = new ModuleNode(Id(), Lines(0, 20),
                [.. declared, Procedure("First", 5, 7), Procedure("Second", 11, 13), Procedure("Helper", 17, 18, AccessModifier.Private)]),
            Trivia = [.. (isController ? Annotated(0, RDWebAnnotations.Controller, "api") : []), .. Annotated(4, RDWebAnnotations.HttpGet, "first"),
                .. Annotated(10, RDWebAnnotations.HttpGet, "second"), .. written],
        });

    // a file of two blocks. 0 to 2; 3 '@Controller, unless nothing serves an endpoint; 4 the header of Billing; 5; 6 '@HttpGet; 7-8 List; 9 its end; 10 the
    // header of Other, which is no controller; 11; 12-13 Bye; 14 its end; 15 to 18. own is the code of the file's own module.
    private static RDCoreDocument Blocks(bool serves, SyntaxNode[] own, params SyntaxNode[] written)
    {
        static BlockModule Block(string name, int header, int end, SyntaxNode child) => new(name, ModuleType.StdModule, RDCoreDocument.BlockUri(File, name),
            new SourceRange(header, 0, end, 10), new ModuleNode(Id(), Lines(header + 1, end), [child]));
        static BlockBoundaryTriviaNode Boundary(int line, bool isEnd) => new(Id(), Lines(line, line), FileBlockKind.Module, isEnd, "Module");

        return new(File, new ModuleParseResult
        {
            SyntaxTree = new ModuleNode(Id(), Lines(0, 18), [.. own]),
            Trivia = [.. (serves ? Annotated(3, RDWebAnnotations.Controller, "api") : []), Boundary(4, false),
                .. Annotated(6, RDWebAnnotations.HttpGet, "list"), Boundary(9, true), Boundary(10, false), Boundary(14, true), .. written],
            BlockModules = [Block("Billing", 4, 9, Procedure("List", 7, 8)), Block("Other", 10, 14, Procedure("Bye", 12, 13))],
        });
    }

    // the same, whose own module is a controller too: 0 '@Controller; 16 '@HttpGet; 17-18 Home.
    private static RDCoreDocument BlocksOfAController(params SyntaxNode[] written)
        => Blocks(serves: true, [Procedure("Home", 17, 18)],
            [.. Annotated(0, RDWebAnnotations.Controller, "home"), .. Annotated(16, RDWebAnnotations.HttpGet, "home"), .. written]);

    // what the editor says: each finding, where it is and its message. The language server gives a module analyzer one module, as RDCoreDocument.ParseOf cuts
    // it from its file, and a project modules analyzer every module of the project, each cut the same way: never the parse of a file of blocks.
    private static string Editor(RDCoreDocument document)
    {
        ModuleAnalysisContext[] modules = [.. document.ModuleUris.Select(module => new ModuleAnalysisContext(module, document.ParseOf(module)!, null))];
        var ofModules = modules.SelectMany(module => new IllegalAuthorizeAnalyzer().Analyze(module)
            .Select(finding => finding with { Document = module.Document }));
        var ofProject = new IllegalAuthorizeInFileOfBlocksAnalyzer().Analyze(
            new ProjectModulesAnalysisContext(new Uri("file:///c:/app/.rdproj"), new RDCoreProject(), modules));
        return string.Join("; ", ofModules.Concat(ofProject).Select(finding =>
        {
            Assert.IsTrue(document.ParseOf(finding.Document!)!.Trivia.Any(node => node.SourceLocation.Range.Start.Line == finding.Range.Start.Line),
                "it is reported in the module it is written in");
            return $"{finding.Code} {finding.Severity} {TextOf(finding.Range)} {finding.Message}";
        }));
    }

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
    private const string ProtectsNothing = nameof(RDWebResources.IllegalAuthorize_ProtectsNothing);
    private const string Named = nameof(RDWebResources.IllegalAuthorize_Named);
    private const string BesideController = nameof(RDWebResources.IllegalAuthorize_BesideController);
    private const string Cancelled = nameof(RDWebResources.IllegalAuthorize_Cancelled);

    // a standard-module controller, its lines in the order they are written: an annotation with its arguments, if any, after a space, separated by a bar; a
    // blank line for an empty string; and a public Function for "First" or "Second", served by GET.
    private static RDCoreDocument Written(params string[] lines)
    {
        var document = ModuleDocument.Standard("Orders");
        var above = new List<(string Name, string[] Arguments)>();
        foreach (var line in lines)
        {
            if (line is "First" or "Second")
            {
                above.Add((RDWebAnnotations.HttpGet, [line]));
                document.Member(line, MemberKind.Function, [.. above]);
                above.Clear();
            }
            else if (line.Length == 0)
            {
                // the annotations above a blank line are written on their own.
                foreach (var (name, arguments) in above)
                {
                    document.Annotation(name, arguments);
                }

                above.Clear();
                document.Blank();
            }
            else
            {
                var parts = line.Split(' ');
                above.Add((parts[0], parts.Length > 1 ? parts[1].Split('|') : []));
            }
        }

        return document.Build();
    }

    [TestMethod]
    [DataRow(new[] { "Controller", "Authorize Admins", "First" }, 1, DisplayName = "under '@Controller, one action")]
    [DataRow(new[] { "Authorize Admins", "Controller", "First", "", "Second" }, 0, DisplayName = "above '@Controller")]
    public void AnAuthorizeWithTheControllerAboveAnAction_IsIllegal(string[] written, int line)
        => AssertRefused(Written(written), line, BesideController);

    [TestMethod]
    [DataRow(new[] { "Controller", "", "Authorize Admins", "First", "", "Second" }, "First[Admins], Second",
        DisplayName = "a blank line under '@Controller")]
    [DataRow(new[] { "Controller", "", "First", "", "Controller", "Authorize Admins", "Second" }, "First, Second[Admins]",
        DisplayName = "a '@Controller below the first procedure, which is not the module's")]
    public void AnAuthorizeThatOnlyLooksToBeBesideTheController_IsLegal(string[] written, string served)
    {
        var document = Written(written);

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual(served, Startup(document));
    }

    [TestMethod]
    [DataRow(new[] { "Controller", "AllowAnonymous", "Authorize Admins", "", "First" }, 2, Cancelled, DisplayName = "on the controller")]
    [DataRow(new[] { "Controller", "AllowAnonymous", "", "First", "Authorize Admins", "Second" }, 6, Cancelled, DisplayName = "on the second action")]
    [DataRow(new[] { "Controller", "AllowAnonymous", "Authorize |Admins", "", "First" }, 2, PolicyLeftOut, DisplayName = "no policy, which is said first")]
    public void AnAuthorizeUnderTheControllersAllowAnonymous_IsIllegal(string[] written, int line, string reason)
        => AssertRefused(Written(written), line, reason);

    // one finding, at the '@Authorize's line, and the start refused there.
    private static void AssertRefused(RDCoreDocument document, int line, string reason)
    {
        var message = Message(reason, RDWebAnnotations.Authorize);
        Assert.AreEqual(Finding(new SourceRange(line, 0, line, 60), message), Editor(document));
        Assert.AreEqual(Refused("Orders", line, message), Startup(document));
    }

    [TestMethod]
    [DataRow(new[] { "Controller", "AllowAnonymous", "First" }, "First", DisplayName = "'@AllowAnonymous on the action, under '@Controller")]
    [DataRow(new[] { "Controller", "AllowAnonymous", "", "First" }, "First", DisplayName = "'@AllowAnonymous on the controller, alone")]
    [DataRow(new[] { "Controller", "Authorize Admins", "", "First", "", "AllowAnonymous", "Second" }, "First[Admins], Second[Admins]",
        DisplayName = "'@AllowAnonymous on one action of an authorized controller")]
    public void AnAllowAnonymousThatCancelsNoAuthorize_IsNotReported(string[] written, string served)
    {
        var document = Written(written);

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual(served, Startup(document));
    }

    // 2 '@AllowAnonymous and 3 '@Controller, above the header of Billing; 5 '@Authorize, on its action.
    [TestMethod]
    public void InABlockUnderAllowAnonymous_AnAuthorize_IsIllegal()
    {
        var document = Blocks(serves: true, [],
            [.. Annotated(2, RDWebAnnotations.AllowAnonymous), .. Annotated(5, RDWebAnnotations.Authorize, "Admins")]);

        var message = Message(Cancelled, RDWebAnnotations.Authorize);
        Assert.AreEqual(Finding(Lines(5, 5).Range, message), Editor(document));
        Assert.AreEqual(Refused("Billing", 5, message), Startup(document));
    }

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
    [DataRow("Authorize", "Admins", 8, ProtectsNothing, DisplayName = "a blank line under it, above the second procedure")]
    [DataRow("Authorize", "Admins", 12, ProtectsNothing, DisplayName = "in a procedure's body")]
    [DataRow("Authorize", "Admins", 16, ProtectsNothing, DisplayName = "above a private procedure")]
    [DataRow("Authorize", "Admins", 20, ProtectsNothing, DisplayName = "after the last procedure")]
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
    public void ALegalAuthorize_ProtectsWhatItIsWrittenOn_AndIsNotReported(string name, string? arguments, int line, string served)
    {
        var document = Module(isController: true, Annotated(line, name, arguments));

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual(served, Startup(document));
    }

    // a declaration on line 2, by its name in the rows below.
    private static SyntaxNode Declared(string declaration)
    {
        MemberDeclarationNode Member(MemberKind kind, AccessModifier access = AccessModifier.Public) => new(Id(), Lines(2, 2), [], "Declared", kind, access);
        return declaration switch
        {
            "Declare Sub" => new ExternalMemberDeclarationNode(Id(), Lines(2, 2), [], "Sleep", "kernel32", true, MemberKind.ExternalProcedure),
            "Declare Function" => new ExternalMemberDeclarationNode(Id(), Lines(2, 2), [], "GetTickCount", "kernel32", true, MemberKind.ExternalFunction),
            "Private Sub" => Member(MemberKind.Procedure, AccessModifier.Private),
            "Public Sub" => Member(MemberKind.Procedure),
            "Public Function" => Member(MemberKind.Function),
            "variable" => new VariableDeclarationNode(Id(), Lines(2, 2), "db", []),
            "constant" => new ConstantDeclarationNode(Id(), Lines(2, 2), "Limit", ConstKind.ModuleMember, []),
            _ => Member(Enum.Parse<MemberKind>(declaration)),
        };
    }

    // directly above the module's first declaration, an '@Authorize is that declaration's when it can be, though it is written with the '@Controller.
    [TestMethod]
    [DataRow("Declare Sub")]
    [DataRow("Declare Function")]
    [DataRow(nameof(MemberKind.Event))]
    [DataRow(nameof(MemberKind.PropertyGet))]
    [DataRow(nameof(MemberKind.PropertyLet))]
    [DataRow(nameof(MemberKind.PropertySet))]
    [DataRow("Private Sub")]
    [DataRow("Public Sub", DisplayName = "a public Sub with no route")]
    [DataRow("Public Function", DisplayName = "a public Function with no route")]
    public void AnAuthorizeOfADeclarationThatServesNoEndpoint_IsIllegal(string declaration)
    {
        var document = Module(isController: true, [Declared(declaration)], Annotated(1, RDWebAnnotations.Authorize, "Admins"));

        var message = Message(ProtectsNothing, RDWebAnnotations.Authorize);
        Assert.AreEqual(Finding(Lines(1, 1).Range, message), Editor(document));
        Assert.AreEqual(Refused("Orders", 1, message), Startup(document));
    }

    // no member of these declarations: the '@Authorize above one is the module's, and protects each of its endpoints. So is one above a Declare, with a blank
    // line between.
    [TestMethod]
    [DataRow("variable", 1)]
    [DataRow("constant", 1)]
    [DataRow(nameof(MemberKind.Enum), 1)]
    [DataRow(nameof(MemberKind.UserDefinedType), 1)]
    [DataRow("Declare Sub", 0, DisplayName = "Declare Sub, a blank line between")]
    public void AnAuthorizeOfTheModule_AboveADeclaration_ProtectsEachEndpoint(string declaration, int line)
    {
        var document = Module(isController: true, [Declared(declaration)], Annotated(line, RDWebAnnotations.Authorize, "Admins"));

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual("First[Admins], Second[Admins]", Startup(document));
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

        var message = Message(ProtectsNothing, RDWebAnnotations.Authorize);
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

    // what is written outside the blocks is the file's own module's. When that module serves no endpoint and a block does, it protects nothing.
    [TestMethod]
    [DataRow("Authorize", 1, false, ProtectsNothing, DisplayName = "above the header, a blank line between")]
    [DataRow("Authorize", 4, false, ProtectsNothing, DisplayName = "on the header line")]
    [DataRow("Authorize", 9, false, ProtectsNothing, DisplayName = "on the end line")]
    [DataRow("Authorize", 10, false, ProtectsNothing, DisplayName = "on the header line of a block that serves no endpoint")]
    [DataRow("Authorize", 16, false, ProtectsNothing, DisplayName = "after the blocks")]
    [DataRow("Authorize$", 1, false, MalformedName, DisplayName = "malformed, above the header")]
    [DataRow("Folder", 1, true, Named, DisplayName = "named in text above the header")]
    [DataRow("Folder", 4, true, Named, DisplayName = "named in text on the header line")]
    public void InAFileOfBlocksWhoseOwnModuleServesNoEndpoint_AnAuthorizeOutsideTheBlocks_IsAnError(
        string name, int line, bool namesAuthorize, string reason)
    {
        var document = Blocks(serves: true, [], Annotated(line, name, "Admins", namesAuthorize ? new[] { "Authorize" } : []));

        var message = Message(reason, name);
        Assert.AreEqual(Finding(namesAuthorize ? LeftoverOf(line).Range : Lines(line, line).Range, message), Editor(document));
        Assert.AreEqual(Refused("Orders", line, message), Startup(document));
    }

    [TestMethod]
    [DataRow("a variable", DisplayName = "a variable under it")]
    [DataRow("a procedure", DisplayName = "in a procedure")]
    public void InAFileOfBlocksWhoseOwnModuleServesNoEndpoint_AnAuthorizeWithCodeOfThatModule_IsAnError(string code)
    {
        SyntaxNode own = code == "a variable" ? new VariableDeclarationNode(Id(), Lines(2, 2), "db", []) : Procedure("Own", 0, 2);
        var document = Blocks(serves: true, [own], Annotated(1, RDWebAnnotations.Authorize));

        var message = Message(ProtectsNothing, RDWebAnnotations.Authorize);
        Assert.AreEqual(Finding(Lines(1, 1).Range, message), Editor(document));
        Assert.AreEqual(Refused("Orders", 1, message), Startup(document));
    }

    [TestMethod]
    public void InABlockThatServesAnEndpoint_AnIllegalAuthorize_IsAnError_ThatNamesTheBlock()
    {
        var document = Blocks(serves: true, [], Annotated(5, "Authorize$"));

        Assert.AreEqual(Finding(Lines(5, 5).Range, Message(MalformedName, "Authorize$")), Editor(document));
        Assert.AreEqual(Refused("Billing", 5, Message(MalformedName, "Authorize$")), Startup(document));
    }

    [TestMethod]
    [DataRow("Authorize", 2, "List[Admins]", DisplayName = "directly above the header")]
    [DataRow("Authorize", 5, "List[Admins]", DisplayName = "on the block's procedure")]
    [DataRow("Authorize$", 11, "List", DisplayName = "malformed, in a block that serves no endpoint")]
    public void InAFileOfBlocks_AnAuthorizeOfABlock_OrInOneThatServesNoEndpoint_IsNoError(string name, int line, string served)
    {
        var document = Blocks(serves: true, [], Annotated(line, name, "Admins"));

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual(served, Startup(document));
    }

    [TestMethod]
    [DataRow("Authorize", 1)]
    [DataRow("Authorize", 4)]
    [DataRow("Authorize$", 5)]
    public void InAFileOfBlocksThatServesNoEndpoint_NoAuthorizeIsIllegal(string name, int line)
    {
        var document = Blocks(serves: false, [], Annotated(line, name));

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual(string.Empty, Startup(document));
    }

    // the '@Authorize of a file's own controller protects that module's endpoints, and not those of the block under it.
    [TestMethod]
    [DataRow(1, DisplayName = "above the header of a block that serves an endpoint, a blank line between")]
    [DataRow(10, DisplayName = "on the header line of a block that serves none")]
    public void InAFileOfBlocks_TheAuthorizeOfTheFilesOwnController_IsLegal(int line)
    {
        var document = BlocksOfAController(Annotated(line, RDWebAnnotations.Authorize, "Admins"));

        Assert.AreEqual(string.Empty, Editor(document));
        Assert.AreEqual("Home[Admins], List", Startup(document));
    }

    // the header's line is the block's to a reader, whatever the file's own module serves. The two analyzers do not report one annotation twice.
    [TestMethod]
    [DataRow("Authorize", 4, ProtectsNothing, DisplayName = "on the header line")]
    [DataRow("Authorize$", 4, MalformedName, DisplayName = "malformed, on the header line")]
    [DataRow("Authorize$", 1, MalformedName, DisplayName = "malformed, above the header")]
    public void InAFileOfBlocks_AnIllegalAuthorizeOfTheFilesOwnController_IsReportedOnce(string name, int line, string reason)
    {
        var document = BlocksOfAController(Annotated(line, name, "Admins"));

        Assert.AreEqual(Finding(Lines(line, line).Range, Message(reason, name)), Editor(document));
        Assert.AreEqual(Refused("Orders", line, Message(reason, name)), Startup(document));
    }
}
