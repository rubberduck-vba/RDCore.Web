using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Workspace;
using RDCore.Web.Endpoints;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// <c>RDW00009</c> (<see cref="RDWebDiagnostics.IllegalAuthorize"/>) in a file of blocks: an <c>'@Authorize</c> written outside the blocks, which protects no
/// endpoint of theirs.
/// </summary>
/// <remarks>
/// What is written outside the blocks of a file is its own module's, and a module analyzer is given one module, without the blocks. It is reported as an
/// error when a block of the file serves an endpoint: on the header line of that block, and anywhere in the file's own module when that module serves none.
/// What <see cref="IllegalAuthorizeAnalyzer"/> reports of the file's own module is not reported again. The host refuses to start on the same annotations.
/// </remarks>
public sealed class IllegalAuthorizeInFileOfBlocksAnalyzer : IProjectModulesAnalyzer
{
    /// <inheritdoc/>
    public IReadOnlyList<RDCoreDiagnosticCode> Codes => [RDWebDiagnostics.IllegalAuthorize];

    /// <inheritdoc/>
    public bool ReadsSemantics => false;

    /// <inheritdoc/>
    public IEnumerable<AnalyzerFinding> Analyze(ProjectModulesAnalysisContext context)
        => from file in context.Modules.GroupBy(module => RDCoreDocument.FileOf(module.Document))
           from own in file.Where(module => !module.ParseResult.BlockLines.IsEmpty)
           let blocks = file.Where(module => module.ParseResult.BlockRange is not null).Select(module => module.ParseResult)
           from illegal in RDWebIllegalAuthorize.Of(own.ParseResult, own.ModuleName, blocks)
               .Except(RDWebIllegalAuthorize.Of(own.ParseResult, own.ModuleName))
           select new AnalyzerFinding(RDWebDiagnostics.IllegalAuthorize, illegal.Range, DiagnosticSeverity.Error, illegal.Reason) { Document = own.Document };
}
