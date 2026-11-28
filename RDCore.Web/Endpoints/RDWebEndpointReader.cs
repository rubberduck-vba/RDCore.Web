using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Workspace;
using System.Collections.Immutable;
using System.Globalization;

namespace RDCore.Web.Endpoints;

/// <summary>
/// Reads the endpoints a module declares from its annotations: <c>'@Controller</c> in its declarations section, or above the header of its block
/// (<c>Module Name</c>, <c>Class Name</c>) for the module of a block of a file, with the <c>'@KeptMachine</c> that names its machines' key, and
/// <c>'@HttpGet</c> or <c>'@HttpPost</c> immediately above each public <c>Sub</c> or <c>Function</c> that serves one, with the <c>'@FromBody</c> that
/// names its body parameter and the <c>'@NewMachine</c> that makes its key's machine.
/// </summary>
public static class RDWebEndpointReader
{
    /// <summary>
    /// The endpoints a module declares.
    /// </summary>
    /// <param name="parse">
    /// The module's parse; for a file that has blocks, the parse of the one module (<see cref="RDCoreDocument.ParseOf"/>).
    /// </param>
    /// <param name="moduleName">The module's name.</param>
    /// <returns>
    /// One endpoint for each HTTP method annotation of each public procedure, in the order they are written; none for a module that is not a controller. A
    /// <c>Private</c> or <c>Friend</c> procedure serves no endpoint.
    /// </returns>
    /// <exception cref="RDWebEndpointException">
    /// An annotation declares an endpoint that cannot be served (<see cref="RDWebEndpoint.FromAnnotation"/>), or the module is a class with a default
    /// instance (<c>Attribute VB_PredeclaredId = True</c>, <strong>MS-VBAL §5.2.4.1.2</strong>) that serves an endpoint: a default instance never handles a
    /// request.
    /// </exception>
    public static ImmutableArray<RDWebEndpoint> Read(ModuleParseResult parse, string moduleName)
    {
        var actions = Actions(parse, moduleName).ToImmutableArray();
        if (actions.Length > 0 && parse.SyntaxTree!.IsPredeclared())
        {
            throw new RDWebEndpointException(string.Format(CultureInfo.CurrentUICulture, RDWebResources.Endpoint_PredeclaredController, moduleName));
        }

        return [.. actions.SelectMany(action => action.Annotations.Select(action.EndpointOf))];
    }

    /// <summary>
    /// The endpoints every module of a program declares: the modules of its documents (<see cref="IComposedProgram.Documents"/>), each file's own module
    /// and the module of each of its blocks (<see cref="RDCoreDocument.ModuleUris"/>), each named as RD-VBA names it (<see cref="RDCoreDocument.NameOf"/>).
    /// </summary>
    /// <param name="program">The program.</param>
    /// <returns>The endpoints of each module (<see cref="Read(ModuleParseResult, string)"/>), in the order of the documents and of their modules.</returns>
    /// <exception cref="RDWebEndpointException">
    /// An annotation declares an endpoint that cannot be served (<see cref="RDWebEndpoint.FromAnnotation"/>).
    /// </exception>
    public static ImmutableArray<RDWebEndpoint> Read(IComposedProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        return [.. program.Documents.SelectMany(document => document.ModuleUris.SelectMany(module
            => document.ParseOf(module) is { } parse && document.NameOf(module) is { } name ? Read(parse, name) : []))];
    }

    // each public procedure of a controller module that an HTTP method annotation serves, in the order they are written; none for a module that is not a
    // controller. What the host serves and what the diagnostics say of an action are both read here.
    internal static IEnumerable<RDWebAction> Actions(ModuleParseResult parse, string moduleName)
    {
        if (parse.SyntaxTree is not { } module
            || parse.GetModuleAnnotations().FirstOrDefault(annotation => annotation.IsNamed(RDWebAnnotations.Controller)) is not { } controller)
        {
            yield break;
        }

        var controllerRoute = controller.GetStringArgument();

        // a '@KeptMachine without an argument names an empty key, which no route parameter has: each endpoint of the module refuses it.
        var keptMachineKey = parse.GetModuleAnnotations().FirstOrDefault(annotation => annotation.IsNamed(RDWebAnnotations.KeptMachine)) is { } kept
            ? kept.GetStringArgument() ?? string.Empty
            : null;
        foreach (var procedure in module.Children.OfType<MemberDeclarationNode>().Where(IsPublicProcedure))
        {
            var annotations = parse.GetAnnotations(procedure);
            var methods = annotations.Where(annotation => RDWebAnnotations.HttpMethodOf(annotation.Name) is not null).ToImmutableArray();
            if (methods.Length > 0)
            {
                var body = annotations.FirstOrDefault(annotation => annotation.IsNamed(RDWebAnnotations.FromBody))?.GetStringArgument();
                var makesMachine = annotations.Any(annotation => annotation.IsNamed(RDWebAnnotations.NewMachine));
                yield return new RDWebAction(moduleName, controllerRoute, procedure, methods, body, keptMachineKey, makesMachine);
            }
        }
    }

    private static bool IsPublicProcedure(MemberDeclarationNode member)
        => member.MemberKind is MemberKind.Procedure or MemberKind.Function
            && member.AccessModifier is AccessModifier.Implicit or AccessModifier.Public or AccessModifier.Global;
}
