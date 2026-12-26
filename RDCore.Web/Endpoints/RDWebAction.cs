using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using System.Collections.Immutable;

namespace RDCore.Web.Endpoints;

// a public procedure of a controller module, the HTTP method annotations that serve it, the parameter its '@FromBody names, if any, the route parameter
// its controller's '@KeptMachine names, if any, and whether it has '@NewMachine. A parameter declared as the library's RequestContext is given the request,
// and one declared as its Configuration the host's settings: neither is bound from the route, the query or the body. IsProgramType says whether a name alone,
// written as a type in the action's declaration, is a type of the program's own (none is, when it is null). The descriptions are the procedure's and its
// module's. Authorize is each '@Authorize of the controller, then of the procedure, AllowAnonymous whether either has '@AllowAnonymous, and Written every
// annotation attached to the procedure, whoever declares it.
internal sealed record class RDWebAction(string ModuleName, string? ControllerRoute, MemberDeclarationNode Procedure,
    ImmutableArray<AnnotationTriviaNode> Annotations, string? ExplicitBody, string? KeptMachineKey = null, bool MakesMachine = false,
    Func<string, bool>? IsProgramType = null, string? Description = null, string? ControllerDescription = null,
    ImmutableArray<AnnotationTriviaNode> Authorize = default, bool AllowAnonymous = false, ImmutableArray<AnnotationTriviaNode> Written = default)
{
    // the module the procedure is declared in: a parameter written without a type may have one from it.
    public required ModuleNode Module { get; init; }

    public ImmutableArray<ParameterDeclarationNode> Parameters { get; } = [.. Procedure.Children.OfType<ParameterDeclarationNode>()];

    // the endpoint one of the action's annotations declares (RDWebEndpoint.FromAnnotation), which throws when it cannot be served. Each '@Authorize names
    // its policy, or none (an empty string); one whose arguments do not match its declaration is never served, since the host refuses it first
    // (RDWebEndpointReader.Read), and the diagnostics read no policy.
    public RDWebEndpoint EndpointOf(AnnotationTriviaNode annotation)
    {
        var isProgramType = IsProgramType ?? (_ => false);
        var configuration = NamesOf(parameter => RDWebParameters.IsConfiguration(parameter, isProgramType));
        return RDWebEndpoint.FromAnnotation(ModuleName, ControllerRoute, Procedure.Name, NamesOf(_ => true), annotation.Name,
            RDWebAnnotationArguments.TextOf(annotation, "Route"), ExplicitBody, KeptMachineKey, MakesMachine,
            [.. NamesOf(parameter => RDWebParameters.IsRequestContext(parameter, isProgramType)), .. configuration],
            returnsValue: Procedure.MemberKind is MemberKind.Function)! with
        {
            ConfigurationParameters = configuration,
            SingleValueParameters = NamesOf(parameter => RDWebParameters.IsSingleValue(parameter, Module)),
            ReturnsResult = RDWebParameters.ReturnsResult(Procedure, isProgramType),
            Description = Description,
            ControllerDescription = ControllerDescription,
            AuthorizePolicies = Authorize.IsDefault ? []
                : [.. Authorize.Select(authorize => RDWebAnnotationArguments.TextOf(authorize, "Policy") ?? string.Empty)],
            AllowsAnonymous = AllowAnonymous,
        };
    }

    private ImmutableArray<string> NamesOf(Func<ParameterDeclarationNode, bool> isGiven)
        => [.. Parameters.Where(isGiven).Select(parameter => parameter.Name)];
}
