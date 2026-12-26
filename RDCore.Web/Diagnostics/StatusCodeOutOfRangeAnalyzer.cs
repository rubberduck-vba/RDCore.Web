using System.Globalization;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.Values.Abstract;
using RDCore.SDK.Semantics.Flags;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// <c>RDW00007</c> (<see cref="RDWebDiagnostics.StatusCodeOutOfRange"/>): a call of the RDWeb library's <c>Results.Status</c> gives a code that is not an HTTP
/// status code.
/// </summary>
/// <remarks>
/// <c>Results.Status</c> raises error 5 for a code below 100 or above 599, so a request that reaches the call is a <c>500</c>. It is reported at the code, as
/// an error, when the code is a numeric literal, given first or as <c>code:=</c>, and the call is written <c>RDWeb.Results.Status</c> or
/// <c>Results.Status</c>. The second may call a module of the project, so it is reported only when the host states that the call is bound to a library
/// (<see cref="ValueExpressionSemanticFlags.BoundToLibrary"/>). An unqualified <c>Status</c> is not reported.
/// </remarks>
public sealed class StatusCodeOutOfRangeAnalyzer : IModuleAnalyzer
{
    private const string Library = "RDWeb";
    private const string Module = "Results";
    private const string Function = "Status";
    private const string CodeParameter = "code";

    /// <summary>
    /// The least HTTP status code <c>Results.Status</c> takes.
    /// </summary>
    public const int LeastCode = 100;

    /// <summary>
    /// The greatest HTTP status code <c>Results.Status</c> takes.
    /// </summary>
    public const int GreatestCode = 599;

    /// <inheritdoc/>
    public IReadOnlyList<RDCoreDiagnosticCode> Codes => [RDWebDiagnostics.StatusCodeOutOfRange];

    /// <inheritdoc/>
    public IEnumerable<AnalyzerFinding> Analyze(ModuleAnalysisContext context)
    {
        if (context.ParseResult.SyntaxTree is not { } module)
        {
            yield break;
        }

        var ofALibrary = (context.Semantics?.Procedures ?? []).SelectMany(procedure => procedure.Expressions)
            .Where(fact => fact.Flags.HasFlag(ValueExpressionSemanticFlags.BoundToLibrary)).Select(fact => fact.Node).ToHashSet();
        foreach (var call in SyntaxNodeWalk.Descendants(module).OfType<IndexExpressionNode>().Where(call => IsStatus(call, ofALibrary)))
        {
            if (IndexExpressionNode.ArgumentFor(call.Arguments, 0, CodeParameter) is LiteralExpressionNode { StaticValue: VBNumericTypedValue value } literal
                && value.AsDouble is < LeastCode or > GreatestCode)
            {
                var written = literal.Spelling ?? value.AsDouble.ToString(CultureInfo.InvariantCulture);
                yield return new AnalyzerFinding(RDWebDiagnostics.StatusCodeOutOfRange, literal.SourceLocation.Range, DiagnosticSeverity.Error,
                    AnalyzerMessages.Format(RDWebResources.StatusCodeOutOfRange_Message, written, LeastCode, GreatestCode));
            }
        }
    }

    // a call of RDWeb.Results.Status, or one of Results.Status that is bound to a library.
    private static bool IsStatus(IndexExpressionNode call, HashSet<SyntaxNodeId> ofALibrary)
        => call.Callee is MemberAccessExpressionNode { Member: var member, Owner: var owner } && Is(member, Function)
            && owner switch
            {
                SimpleNameExpressionNode name => Is(name, Module) && ofALibrary.Contains(call.Identity),
                MemberAccessExpressionNode { Member: var module, Owner: SimpleNameExpressionNode library } => Is(module, Module) && Is(library, Library),
                _ => false,
            };

    private static bool Is(SimpleNameExpressionNode name, string expected)
        => string.Equals(name.IdentifierName, expected, StringComparison.OrdinalIgnoreCase);
}
