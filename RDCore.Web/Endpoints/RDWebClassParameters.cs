using Microsoft.AspNetCore.Http;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Semantics;
using RDCore.Web.Hosting;
using System.Globalization;

namespace RDCore.Web.Endpoints;

// a parameter of an action served for GET that no address can give a value to (RDW00010): its type is a class, Object, an array or a user-defined type, and
// RDWeb doesn't fill it. Every GET request would fail, so the host refuses to start (CheckAsync) and the editor reports it (ClassParameterOfGetAnalyzer):
// both ask Of.
internal static class RDWebClassParameters
{
    // each such parameter of the action once, with what to say of it. typeOf is the host's binding of a parameter's declared type: the kind, of its elements
    // for an array, and whether it is one; a kind of null is a type that did not resolve.
    public static IEnumerable<(ParameterDeclarationNode Parameter, string Message)> Of(RDWebAction action, IReadOnlyCollection<RDWebEndpoint> endpoints,
        Func<ParameterDeclarationNode, (DeclaredTypeKind? Kind, bool IsArray)> typeOf)
    {
        var answersAnother = endpoints.Any(endpoint => !HttpMethods.IsGet(endpoint.HttpMethod));
        foreach (var parameter in Candidates(action, endpoints))
        {
            // an array first: no address fills one, whatever its elements are, known or not.
            var (kind, isArray) = typeOf(parameter);
            var type = isArray ? RDWebResources.ClassParameterOfGet_Array
                : kind switch
                {
                    DeclaredTypeKind.Class => RDWebResources.ClassParameterOfGet_Class,
                    DeclaredTypeKind.Object => RDWebResources.ClassParameterOfGet_Object,
                    DeclaredTypeKind.UserDefinedType => RDWebResources.ClassParameterOfGet_UserDefinedType,
                    _ => null,
                };
            if (type is null)
            {
                continue;
            }

            var procedure = action.Procedure.Name;
            var advice = Format(answersAnother ? RDWebResources.ClassParameterOfGet_Split : RDWebResources.ClassParameterOfGet_UsePost, procedure);
            var message = Format(RDWebResources.ClassParameterOfGet_Message, parameter.Name, procedure, type, advice);
            yield return (parameter, kind is DeclaredTypeKind.Class && !isArray ? $"{message} {RDWebResources.ClassParameterOfGet_Service}" : message);
        }
    }

    // refuses a program that has such a parameter. The program's schemas, which take a session of their own, are asked for only when a declaration may
    // name such a type.
    public static async Task CheckAsync(IComposedProgram program, CancellationToken cancellationToken)
    {
        var served = RDWebEndpointReader.ModulesOf(program)
            .SelectMany(module => RDWebEndpointReader.Actions(module.Parse, module.Name, module.IsProgramModule))
            .Select(action => (Action: action, Endpoints: (IReadOnlyCollection<RDWebEndpoint>)[.. action.Annotations.Select(action.EndpointOf)]))
            .Where(each => Candidates(each.Action, each.Endpoints).Any())
            .ToArray();
        if (served.Length == 0 || await program.JsonSchemasAsync(RDWebOpenApi.SchemaPrefix, cancellationToken) is not { } schemas)
        {
            return;
        }

        foreach (var (action, endpoints) in served)
        {
            var signature = schemas.SignatureOf(action.ModuleName, action.Procedure.Name);
            foreach (var (parameter, message) in Of(action, endpoints, declared => TypeOf(signature, declared)))
            {
                var line = (parameter.NameRange ?? parameter.SourceLocation.Range).Start.Line + 1;
                throw new RDWebStartupException(Format(RDWebResources.Startup_ClassParameterOfGet, action.ModuleName, line, message));
            }
        }
    }

    // the parameters a GET binds from its address whose declaration may name such a type: decided from the declaration alone. An Optional one that no route
    // names runs without a value, and a ParamArray with none.
    private static IEnumerable<ParameterDeclarationNode> Candidates(RDWebAction action, IReadOnlyCollection<RDWebEndpoint> endpoints)
        => action.Parameters.Where(parameter => !parameter.IsParamArray && MayNameSuchType(parameter)
            && endpoints.Any(endpoint => HttpMethods.IsGet(endpoint.HttpMethod) && !endpoint.ContextParameters.Contains(parameter.Name)
                && (!parameter.IsOptional || endpoint.RouteParameters.Contains(parameter.Name))));

    private static bool MayNameSuchType(ParameterDeclarationNode parameter)
        => parameter.IsArray || parameter.Children.OfType<AsTypeExpressionNode>().Any(declared => declared.IsArrayDef)
            || RDWebParameters.ObjectTypeOf(parameter) is not null;

    private static (DeclaredTypeKind? Kind, bool IsArray) TypeOf(ProcedureJsonSchema? signature, ParameterDeclarationNode declared)
        => signature?.Parameters.FirstOrDefault(parameter => string.Equals(parameter.Name, declared.Name, StringComparison.OrdinalIgnoreCase)) is { } found
            ? (found.TypeKind, found.IsArray)
            : (null, false);

    private static string Format(string format, params object[] arguments) => string.Format(CultureInfo.CurrentUICulture, format, arguments);
}
