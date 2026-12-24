using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Workspace;
using RDCore.Web.Endpoints;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// <c>RDW00009</c> (<see cref="RDWebDiagnostics.IllegalAuthorize"/>): an <c>'@Authorize</c> that protects nothing, or lets more users in than it says, in a
/// module that serves an endpoint.
/// </summary>
/// <remarks>
/// It is reported as an error: at the annotation when an argument follows a policy left out or blank (<c>'@Authorize , "Admins"</c>), when its name is
/// written with a type character or in brackets (<c>'@Authorize$</c>, <c>'@[Authorize]</c>), and when it is attached to neither a module nor a declaration;
/// and at the text left over after another annotation, when that text names it. In a file of blocks, it is reported too where it is written on the header line
/// of a block that serves an endpoint, or above that header with a blank line between. The host refuses to start on the same annotations. An annotation of any
/// other name, such as <c>'@Authorise</c>, is not an <c>'@Authorize</c>.
/// </remarks>
public sealed class IllegalAuthorizeAnalyzer : IModuleAnalyzer
{
    /// <inheritdoc/>
    public IReadOnlyList<RDCoreDiagnosticCode> Codes => [RDWebDiagnostics.IllegalAuthorize];

    /// <inheritdoc/>
    public IEnumerable<AnalyzerFinding> Analyze(ModuleAnalysisContext context)
        => RDWebIllegalAuthorize.Of(new RDCoreDocument(context.Document, context.ParseResult))
            .Select(illegal => new AnalyzerFinding(RDWebDiagnostics.IllegalAuthorize, illegal.Range, DiagnosticSeverity.Error, illegal.Reason));
}
