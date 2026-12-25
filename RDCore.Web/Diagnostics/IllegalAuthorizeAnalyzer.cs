using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.Web.Endpoints;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// <c>RDW00009</c> (<see cref="RDWebDiagnostics.IllegalAuthorize"/>): an <c>'@Authorize</c> that protects no endpoint or less than it seems to, or lets more
/// users in than it says, in a module that serves an endpoint.
/// </summary>
/// <remarks>
/// It is reported as an error: at the annotation when an argument follows a policy left out or blank (<c>'@Authorize , "Admins"</c>), when its name is
/// written with a type character or in brackets (<c>'@Authorize$</c>, <c>'@[Authorize]</c>), and when it is attached to neither the module nor a procedure
/// that serves an endpoint; when it is written with <c>'@Controller</c> directly above an action; when the controller has <c>'@AllowAnonymous</c>; and at the
/// text left over after another annotation, when that text names it. The host refuses to start on the same annotations.
/// An annotation of any other name, such as <c>'@Authorise</c>, is not an <c>'@Authorize</c>. What only the blocks of the module's file make illegal is
/// reported by <see cref="IllegalAuthorizeInFileOfBlocksAnalyzer"/>.
/// </remarks>
public sealed class IllegalAuthorizeAnalyzer : IModuleAnalyzer
{
    /// <inheritdoc/>
    public IReadOnlyList<RDCoreDiagnosticCode> Codes => [RDWebDiagnostics.IllegalAuthorize];

    /// <inheritdoc/>
    public IEnumerable<AnalyzerFinding> Analyze(ModuleAnalysisContext context)
        => RDWebIllegalAuthorize.Of(context.ParseResult, context.ModuleName)
            .Select(illegal => new AnalyzerFinding(RDWebDiagnostics.IllegalAuthorize, illegal.Range, DiagnosticSeverity.Error, illegal.Reason));
}
