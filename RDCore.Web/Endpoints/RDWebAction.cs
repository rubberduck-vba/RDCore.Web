using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using System.Collections.Immutable;

namespace RDCore.Web.Endpoints;

// a public procedure of a controller module, the HTTP method annotations that serve it, the parameter its '@FromBody names, if any, the route parameter
// its controller's '@KeptMachine names, if any, and whether it has '@NewMachine. A parameter declared as the library's RequestContext is given the request,
// and is bound from neither the route, the query nor the body; isProgramModule says which names the program's own modules have. The descriptions are
// the procedure's and its module's. Authorize is each '@Authorize of the controller, then of the procedure, AllowAnonymous whether either has
// '@AllowAnonymous, and Written every annotation attached to the procedure, whoever declares it.
internal sealed record class RDWebAction(string ModuleName, string? ControllerRoute, MemberDeclarationNode Procedure,
    ImmutableArray<AnnotationTriviaNode> Annotations, string? ExplicitBody, string? KeptMachineKey = null, bool MakesMachine = false,
    Func<string, bool>? IsProgramModule = null, string? Description = null, string? ControllerDescription = null,
    ImmutableArray<AnnotationTriviaNode> Authorize = default, bool AllowAnonymous = false, ImmutableArray<AnnotationTriviaNode> Written = default)
{
    public ImmutableArray<ParameterDeclarationNode> Parameters { get; } = [.. Procedure.Children.OfType<ParameterDeclarationNode>()];

    // the endpoint one of the action's annotations declares (RDWebEndpoint.FromAnnotation), which throws when it cannot be served. Each '@Authorize names
    // its policy, or none (an empty string); one whose arguments do not match its declaration is never served, since the host refuses it first
    // (RDWebEndpointReader.Read), and the diagnostics read no policy.
    public RDWebEndpoint EndpointOf(AnnotationTriviaNode annotation)
        => RDWebEndpoint.FromAnnotation(ModuleName, ControllerRoute, Procedure.Name, [.. Parameters.Select(parameter => parameter.Name)], annotation.Name,
            RDWebAnnotationArguments.TextOf(annotation, "Route"), ExplicitBody, KeptMachineKey, MakesMachine,
            [.. Parameters.Where(parameter => RDWebParameters.IsRequestContext(parameter, IsProgramModule ?? (_ => false)))
                .Select(parameter => parameter.Name)],
            returnsValue: Procedure.MemberKind is MemberKind.Function)! with
        {
            ReturnsResult = RDWebParameters.ReturnsResult(Procedure, IsProgramModule ?? (_ => false)),
            Description = Description,
            ControllerDescription = ControllerDescription,
            AuthorizePolicies = Authorize.IsDefault ? []
                : [.. Authorize.Select(authorize => RDWebAnnotationArguments.TextOf(authorize, "Policy") ?? string.Empty)],
            AllowsAnonymous = AllowAnonymous,
        };
}
