using System.Globalization;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.Values.Abstract;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// <c>RDW00007</c> (<see cref="RDWebDiagnostics.StatusCodeOutOfRange"/>): a call of the RDWeb library's <c>Results.Status</c> gives a code that is not an HTTP
/// status code.
/// </summary>
/// <remarks>
/// <c>Results.Status</c> raises error 5 for a code below 100 or above 599, so a request that reaches the call is a <c>500</c>. It is reported at the code, as
/// an error, when the code is a numeric literal, given first or as <c>code:=</c>, and the call is written <c>Results.Status</c> or
/// <c>RDWeb.Results.Status</c>: an unqualified <c>Status</c> may be a procedure of the project, which the module's parse does not tell apart.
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

        foreach (var call in SyntaxNodeWalk.Descendants(module).OfType<IndexExpressionNode>().Where(call => IsStatus(call.Callee)))
        {
            if (CodeOf(call) is { StaticValue: VBNumericTypedValue value } literal && value.AsDouble is < LeastCode or > GreatestCode)
            {
                var written = literal.Spelling ?? value.AsDouble.ToString(CultureInfo.InvariantCulture);
                yield return new AnalyzerFinding(RDWebDiagnostics.StatusCodeOutOfRange, literal.SourceLocation.Range, DiagnosticSeverity.Error,
                    AnalyzerMessages.Format(RDWebResources.StatusCodeOutOfRange_Message, written, LeastCode, GreatestCode));
            }
        }
    }

    // Results.Status, or RDWeb.Results.Status.
    private static bool IsStatus(ExpressionNode callee)
        => callee is MemberAccessExpressionNode { Member: var member, Owner: var owner } && Is(member, Function)
            && owner switch
            {
                SimpleNameExpressionNode name => Is(name, Module),
                MemberAccessExpressionNode { Member: var module, Owner: SimpleNameExpressionNode library } => Is(module, Module) && Is(library, Library),
                _ => false,
            };

    private static bool Is(SimpleNameExpressionNode name, string expected)
        => string.Equals(name.IdentifierName, expected, StringComparison.OrdinalIgnoreCase);

    // the code's argument when it is a literal: the first positional one, or the one named code.
    private static LiteralExpressionNode? CodeOf(IndexExpressionNode call)
    {
        var named = call.Arguments.OfType<NamedArgumentNode>()
            .FirstOrDefault(argument => string.Equals(argument.Name, CodeParameter, StringComparison.OrdinalIgnoreCase));
        var argument = named?.Value ?? call.Arguments.FirstOrDefault(argument => argument is not NamedArgumentNode);
        return (argument is ByValArgumentExpressionNode byVal ? byVal.Operand : argument) as LiteralExpressionNode;
    }
}
