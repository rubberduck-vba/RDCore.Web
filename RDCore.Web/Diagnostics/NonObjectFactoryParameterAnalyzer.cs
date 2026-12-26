using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Semantics;
using RDCore.Web.Endpoints;
using RDCore.Web.Services;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// <c>RDW00006</c> (<see cref="RDWebDiagnostics.NonObjectFactoryParameter"/>): a parameter of the factory of a controller or a service is not of an object
/// type.
/// </summary>
/// <remarks>
/// <para>
/// A controller class with a default instance (<c>'@Controller</c>) is made for each request by its factory, the function <c>'@ControllerFactory</c> names
/// or <see cref="RDWebServiceReader.DefaultFactory"/>; a service class with one (<c>'@Service</c>) is made by its
/// <see cref="RDWebServiceReader.DefaultFactory"/>.
/// The factory runs on the default instance, and each of its parameters is given the service its declared type names: a service is an object, so a
/// parameter of any other type is given nothing, and the host refuses the program. It is reported at each such parameter, as an error.
/// </para>
/// <para>
/// A parameter is of an object type when it is declared as a class, an interface or <c>Object</c>, and is not an array. With the host's facts of the module, its
/// declared type is the resolved one (<see cref="DeclaredTypeKind"/>); a type that did not resolve is not reported. Without them, it is read from the
/// declaration: an array, a <c>ParamArray</c> or a parameter of an intrinsic type other than <c>Object</c> is reported, whether its <c>As</c> clause names the
/// type, or its type character or a <c>Def&lt;Type&gt;</c> directive does; with none of them it is a <c>Variant</c>.
/// </para>
/// </remarks>
public sealed class NonObjectFactoryParameterAnalyzer : IModuleAnalyzer
{
    /// <inheritdoc/>
    public IReadOnlyList<RDCoreDiagnosticCode> Codes => [RDWebDiagnostics.NonObjectFactoryParameter];

    /// <inheritdoc/>
    public IEnumerable<AnalyzerFinding> Analyze(ModuleAnalysisContext context)
    {
        if (context.ParseResult.SyntaxTree is not { } module || !module.IsPredeclared() || FactoryNameOf(context.ParseResult) is not { } factoryName)
        {
            yield break;
        }

        var factory = module.Children.OfType<MemberDeclarationNode>().FirstOrDefault(member => member.MemberKind is MemberKind.Function
            && string.Equals(member.Name, factoryName, StringComparison.OrdinalIgnoreCase));
        if (factory is null)
        {
            yield break;
        }

        foreach (var parameter in factory.Children.OfType<ParameterDeclarationNode>().Where(parameter => !IsObject(context, module, factory, parameter)))
        {
            yield return new AnalyzerFinding(RDWebDiagnostics.NonObjectFactoryParameter, parameter.NameRange ?? parameter.SourceLocation.Range,
                DiagnosticSeverity.Error, AnalyzerMessages.Format(RDWebResources.NonObjectFactoryParameter_Message, parameter.Name, factory.Name));
        }
    }

    // the factory of a controller ('@ControllerFactory, or Create) or of a service (Create); none for a module that is neither.
    private static string? FactoryNameOf(ModuleParseResult parse)
    {
        var annotations = parse.GetModuleAnnotations(RDWebAnnotations.Catalogue);
        if (annotations.Any(annotation => annotation.IsNamed(RDWebAnnotations.Controller)))
        {
            var factory = annotations.FirstOrDefault(annotation => annotation.IsNamed(RDWebAnnotations.ControllerFactory)) is { } annotation
                ? RDWebAnnotationArguments.TextOf(annotation, "Factory")
                : null;
            return factory is { Length: > 0 } ? factory : RDWebServiceReader.DefaultFactory;
        }

        return annotations.Any(annotation => annotation.IsNamed(RDWebAnnotations.Service)) ? RDWebServiceReader.DefaultFactory : null;
    }

    private static bool IsObject(ModuleAnalysisContext context, ModuleNode module, MemberDeclarationNode factory, ParameterDeclarationNode parameter)
    {
        if (parameter.IsParamArray || parameter.IsArray)
        {
            return false;
        }

        var fact = context.Semantics?.Declarations.FirstOrDefault(declaration => declaration.Kind is DeclarationKind.Parameter
            && string.Equals(declaration.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)
            && factory.SourceLocation.Range.Contains(declaration.Location.Range.Start));
        if (fact is not null)
        {
            return (fact.TypeKind is null or DeclaredTypeKind.Object or DeclaredTypeKind.Class) && !fact.IsArray;
        }

        return RDWebParameters.ObjectTypeOf(module, parameter) is not null;
    }
}
