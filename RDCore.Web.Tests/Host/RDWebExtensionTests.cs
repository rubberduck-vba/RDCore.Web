using Microsoft.Extensions.Logging.Abstractions;
using RDCore.SDK.Client;
using RDCore.SDK.Extensibility;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.Diagnostics;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Workspace;
using RDCore.Web.Diagnostics;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using System.Reflection;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// RDCore.Web.Host as the platform starts it: the RDWeb extension, which its assembly declares a diagnostics provider of the <c>RDW</c> codes, as
/// <c>rdc describe-ext</c> reads it, and whose handler answers <c>rdcore/diagnostics/document</c> with RDWeb's findings, each linked to its page.
/// </summary>
[TestClass]
public sealed class RDWebExtensionTests
{
    private static readonly Uri File = new("file:///c:/app/Orders.cls");

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void TheHostsAssembly_DeclaresADiagnosticsProvider_OfTheRDWCodes_AndWhereTheirPagesAre()
    {
        var assembly = typeof(RDWebExtensionApp).Assembly;

        CollectionAssert.Contains(ProvidedCorePlatformCapabilities.Reflect(assembly).ToArray(), nameof(DiagnoseDocument));
        CollectionAssert.Contains(ProvidedCorePlatformCapabilities.Reflect(assembly).ToArray(), nameof(DiagnoseProjectModules));
        var prefix = assembly.GetCustomAttribute<DiagnosticPrefixAttribute>()!;
        Assert.AreEqual(RDWebDiagnostics.Prefix, prefix.Prefix);
        Assert.AreEqual(RDWebDiagnostics.HelpBaseUri, prefix.HelpBaseUri);
    }

    // an analyzer RDCore.Web declares and the extension does not run reports nothing in the editor.
    [TestMethod]
    public void TheExtension_RunsEveryAnalyzerOfRDCoreWeb()
    {
        static Type[] Declared(Type analyzer)
        {
            var declared = typeof(RDWebDiagnostics).Assembly.GetTypes()
                .Where(type => type is { IsClass: true, IsAbstract: false } && analyzer.IsAssignableFrom(type))
                .ToArray();
            Assert.IsNotEmpty(declared);
            return declared;
        }

        CollectionAssert.AreEquivalent(Declared(typeof(IModuleAnalyzer)), RDWebExtensionApp.ModuleAnalyzers.Select(analyzer => analyzer.GetType()).ToArray());
        CollectionAssert.AreEquivalent(Declared(typeof(IProjectModulesAnalyzer)),
            RDWebExtensionApp.ProjectModulesAnalyzers.Select(analyzer => analyzer.GetType()).ToArray());
    }

    [TestMethod]
    public async Task TheExtensionsHandler_ReportsRDWebsFindings_EachLinkedToItsPage()
    {
        // 0 '@Controller; 1 '@HttpPost; 2-4 Function Place(order, note).
        SyntaxNode[] Annotated(int line, string name)
            => [new CommentTriviaNode(Id(line), Lines(line, line), $"'@{name}"), new AnnotationTriviaNode(Id(line + 100), Lines(line, line), name, [])];
        var procedure = new MemberDeclarationNode(Id(2), Lines(2, 4),
            [new ParameterDeclarationNode(Id(20), Lines(2, 2), "order"), new ParameterDeclarationNode(Id(21), Lines(2, 2), "note")], "Place",
            MemberKind.Function, AccessModifier.Public);
        var parse = new ModuleParseResult
        {
            SyntaxTree = new ModuleNode(Id(0), Lines(0, 4), [procedure]),
            Trivia = [.. Annotated(0, RDWebAnnotations.Controller), .. Annotated(1, RDWebAnnotations.HttpPost)],
        };
        var handler = new AnalyzerDiagnosticsHandler(DiagnosticFactory.DeclaredBy(typeof(RDWebExtensionApp).Assembly), RDWebExtensionApp.ModuleAnalyzers,
            NullLogger<AnalyzerDiagnosticsHandler>.Instance);

        var result = await handler.Handle(new DiagnoseDocumentParams { Json = PlatformJson.Serialize(new DiagnoseDocumentPayload(File, 3, parse)) },
            TestContext.CancellationToken);

        CollectionAssert.AreEquivalent(new[] { RDWebDiagnostics.ImplicitBodyBinding.ToString(), RDWebDiagnostics.SeveralBodyParameters.ToString() },
            result.Diagnostics.Select(diagnostic => diagnostic.Code?.String).ToArray());
        foreach (var diagnostic in result.Diagnostics)
        {
            Assert.AreEqual(new Uri($"{RDWebDiagnostics.HelpBaseUri}/{diagnostic.Code?.String?.ToLowerInvariant()}.html"),
                diagnostic.CodeDescription?.Href);
        }
    }

    // every module of the project, over the wire as the language server sends them: each cut from its file, and named.
    [TestMethod]
    public async Task TheExtensionsHandler_ReportsAnAuthorizeAboveABlocksHeader_InTheFilesOwnModule()
    {
        // 0 '@Authorize; 1 blank; 2 '@Controller; 3 the header of Orders; 4 '@HttpGet; 5-6 List; 7 its end.
        var file = new Uri("file:///c:/app/Shop.bas");
        SyntaxNode[] Annotated(int line, string name)
            => [new CommentTriviaNode(Id(line), Lines(line, line), $"'@{name}"), new AnnotationTriviaNode(Id(line + 100), Lines(line, line), name, [])];
        var document = new RDCoreDocument(file, new ModuleParseResult
        {
            SyntaxTree = new ModuleNode(Id(0), Lines(0, 7), []),
            Trivia = [.. Annotated(0, RDWebAnnotations.Authorize), .. Annotated(2, RDWebAnnotations.Controller),
                new BlockBoundaryTriviaNode(Id(3), Lines(3, 3), FileBlockKind.Module, false, "Module"), .. Annotated(4, RDWebAnnotations.HttpGet),
                new BlockBoundaryTriviaNode(Id(7), Lines(7, 7), FileBlockKind.Module, true, "Module")],
            BlockModules = [new BlockModule("Orders", ModuleType.StdModule, RDCoreDocument.BlockUri(file, "Orders"), new SourceRange(3, 0, 7, 10),
                new ModuleNode(Id(8), Lines(4, 7), [new MemberDeclarationNode(Id(5), Lines(5, 6), [], "List", MemberKind.Function, AccessModifier.Public)]))],
        });
        var handler = new ProjectModulesAnalyzerDiagnosticsHandler(DiagnosticFactory.DeclaredBy(typeof(RDWebExtensionApp).Assembly),
            RDWebExtensionApp.ProjectModulesAnalyzers, NullLogger<ProjectModulesAnalyzerDiagnosticsHandler>.Instance);
        var payload = new DiagnoseProjectModulesPayload(new Uri("file:///c:/app/.rdproj"), new RDCoreProject(),
            [.. document.ModuleUris.Select(module
                => new DiagnoseDocumentPayload(module, 3, document.ParseOf(module)!) { ModuleName = document.NameOf(module) })]);

        var result = await handler.Handle(new DiagnoseProjectModulesParams { Json = PlatformJson.Serialize(payload) }, TestContext.CancellationToken);

        var found = result.Modules.Single();
        Assert.AreEqual((file, 3), (found.Document, found.SourceVersion));
        var diagnostic = found.Diagnostics.Single();
        Assert.AreEqual((RDWebDiagnostics.IllegalAuthorize.ToString(), 0), (diagnostic.Code?.String, diagnostic.Range.Start.Line));
    }

    private static SyntaxNodeId Id(int key) => new(File.ToString(), [key]);

    private static SourceLocation Lines(int first, int last) => new() { Uri = File, Range = new SourceRange(first, 0, last, 40) };
}
