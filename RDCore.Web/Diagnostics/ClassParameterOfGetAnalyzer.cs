using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Semantics;
using RDCore.Web.Endpoints;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// <c>RDW00010</c> (<see cref="RDWebDiagnostics.ClassParameterOfGet"/>): a parameter of an action that <c>'@HttpGet</c> serves whose type is a class,
/// <c>Object</c>, an array or a user-defined type, which no address can give a value to.
/// </summary>
/// <remarks>
/// <para>
/// It is reported at the parameter, as an error; the host refuses to start on the same parameter. A parameter that RDWeb gives by its type
/// (<see cref="RDWebEndpoint.ContextParameters"/>) is not reported, nor is a <c>ParamArray</c>, nor an <c>Optional</c> parameter that no route names.
/// </para>
/// <para>
/// The type is the one the host resolved. Without the host's facts of the module, and for a type that did not resolve and is not an array, nothing is
/// reported.
/// </para>
/// </remarks>
public sealed class ClassParameterOfGetAnalyzer : IModuleAnalyzer
{
    /// <inheritdoc/>
    public IReadOnlyList<RDCoreDiagnosticCode> Codes => [RDWebDiagnostics.ClassParameterOfGet];

    /// <inheritdoc/>
    public IEnumerable<AnalyzerFinding> Analyze(ModuleAnalysisContext context)
    {
        if (context.Semantics is not { } semantics)
        {
            yield break;
        }

        foreach (var (_, action, endpoints) in BodyBindings.Served(context))
        {
            foreach (var (parameter, message) in RDWebClassParameters.Of(action, endpoints, declared => TypeOf(semantics, action.Procedure, declared)))
            {
                yield return new AnalyzerFinding(RDWebDiagnostics.ClassParameterOfGet, parameter.NameRange ?? parameter.SourceLocation.Range,
                    DiagnosticSeverity.Error, message);
            }
        }
    }

    private static (DeclaredTypeKind? Kind, bool IsArray) TypeOf(ModuleSemanticsDto semantics, MemberDeclarationNode procedure,
        ParameterDeclarationNode parameter)
        => BodyBindings.ParameterFactOf(semantics, procedure, parameter.Name) is { } fact ? (fact.TypeKind, fact.IsArray) : (null, false);
}
