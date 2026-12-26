using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Workspace;
using RDCore.Web.Hosting;
using System.Collections.Immutable;
using System.Globalization;

namespace RDCore.Web.Endpoints;

/// <summary>
/// Reads the endpoints a module declares from its annotations: <c>'@Controller</c> in its declarations section, or above the header of its block
/// (<c>Module Name</c>, <c>Class Name</c>) for the module of a block of a file, with the <c>'@KeptMachine</c> that names its machines' key, and
/// an HTTP method annotation (<see cref="RDWebAnnotations.HttpMethodOf"/>) immediately above each public <c>Sub</c> or <c>Function</c> that serves one,
/// with the <c>'@FromBody</c> that names its body parameter and the <c>'@NewMachine</c> that makes its key's machine.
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
    /// <c>Private</c> or <c>Friend</c> procedure serves no endpoint. A parameter declared <c>As RequestContext</c> or <c>As Configuration</c> is
    /// the library's (<see cref="RDWebEndpoint.ContextParameters"/>).
    /// </returns>
    /// <exception cref="RDWebEndpointException">
    /// An annotation declares an endpoint that cannot be served (<see cref="RDWebEndpoint.FromAnnotation"/>).
    /// </exception>
    /// <exception cref="Hosting.RDWebStartupException">
    /// An annotation of the controller, or of a procedure that serves an endpoint, whose arguments do not match its declaration
    /// (<see cref="RDWebAnnotations"/>): one missing, one not written as its parameter takes it, such as a number where a name is, or text left over
    /// after it. Or any annotation written in a module that serves an endpoint, attached or not, whichever extension declares it, when the text left over
    /// after it names one of RDWeb's, which nothing reads there. Or an <c>'@Authorize</c> in such a module whose name is written with a type character or in
    /// brackets, that has an argument after a policy left out or blank, that is attached to neither the module nor a procedure that serves an endpoint, that
    /// is written with <c>'@Controller</c> directly above an action, or whose controller has <c>'@AllowAnonymous</c>.
    /// </exception>
    public static ImmutableArray<RDWebEndpoint> Read(ModuleParseResult parse, string moduleName) => Read(parse, moduleName, isProgramType: null, blocks: []);

    // the endpoints of a module of a program: a parameter As RequestContext or As Configuration is the library's unless isProgramType says that the name is
    // a type of the program's own (RDWebParameters.ProgramTypesOf). blocks are the parses of the blocks of the file, for a file's own module
    // (RDWebIllegalAuthorize).
    // An annotation the host reads is refused, before any endpoint is read, when its arguments do not match its declaration. An annotation that text names is
    // looked for first, in all the module's trivia: the annotation the text follows may be attached to a variable, or to nothing.
    private static ImmutableArray<RDWebEndpoint> Read(ModuleParseResult parse, string moduleName, Func<string, bool>? isProgramType,
        IEnumerable<ModuleParseResult> blocks)
    {
        var actions = Actions(parse, moduleName, isProgramType).ToArray();
        if (actions.Length > 0
            && (RDWebAnnotationArguments.Unread(parse.Trivia.OfType<AnnotationTriviaNode>(), moduleName)
                ?? RDWebAnnotationArguments.Refusal(parse.GetModuleAnnotations(RDWebAnnotations.Catalogue), moduleName)) is { } refused)
        {
            throw refused;
        }

        if (RDWebIllegalAuthorize.Of(parse, moduleName, blocks).FirstOrDefault() is { } illegal)
        {
            throw illegal.Refusal;
        }

        foreach (var action in actions)
        {
            if (RDWebAnnotationArguments.Refusal(action.Written, $"{moduleName}.{action.Procedure.Name}") is { } refusedOfAction)
            {
                throw refusedOfAction;
            }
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
    /// <exception cref="Hosting.RDWebStartupException">
    /// An annotation's arguments do not match its declaration, the text left over after one names one of RDWeb's, or an <c>'@Authorize</c> is illegal
    /// (<see cref="Read(ModuleParseResult, string)"/>). In a file that has a block that serves an endpoint, an <c>'@Authorize</c> of the
    /// file's own module, written or named in such text, is illegal too when that module serves none, and always on that block's header line. Or a block of
    /// the program is a <c>Partial</c> module, which RDWeb does not support.
    /// </exception>
    public static ImmutableArray<RDWebEndpoint> Read(IComposedProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        RefusePartialModules(program);
        return [.. ModulesOf(program).SelectMany(module => Read(module.Parse, module.Name, module.IsProgramType,
            module.Address == module.Document.File ? BlocksOf(module.Document) : []))];
    }

    // every module of the program's documents that has a parse and a name, each with what says whether a name
    // alone, written there as a type, is one of the program's own.
    internal static IEnumerable<(RDCoreDocument Document, Uri Address, ModuleParseResult Parse, string Name, Func<string, bool> IsProgramType)> ModulesOf(
        IComposedProgram program)
    {
        var names = program.Documents.SelectMany(document => document.ModuleUris.Select(document.NameOf)).OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var document in program.Documents)
        {
            foreach (var address in document.ModuleUris)
            {
                if (document.ParseOf(address) is { } parse && document.NameOf(address) is { } name)
                {
                    yield return (document, address, parse, name, RDWebParameters.ProgramTypesOf(names, parse.SyntaxTree));
                }
            }
        }
    }

    // a block whose header writes Partial, whatever it holds: each block is read as a whole module here. The message has the file's name without its folder,
    // which is one of the computer that composed the program.
    private static void RefusePartialModules(IComposedProgram program)
    {
        foreach (var document in program.Documents)
        {
            if (document.Parse.BlockModules.FirstOrDefault(block => block.IsPartial) is { } partial)
            {
                throw new RDWebStartupException(string.Format(CultureInfo.CurrentUICulture, RDWebResources.Startup_PartialModule,
                    Uri.UnescapeDataString(document.File.Segments[^1]), partial.Name));
            }
        }
    }

    private static IEnumerable<ModuleParseResult> BlocksOf(RDCoreDocument document)
        => document.Parse.BlockModules.Select(block => document.ParseOf(block.Uri)).OfType<ModuleParseResult>();

    // each public procedure of a controller module that an HTTP method annotation serves, in the order they are written; none for a module that is not a
    // controller. What the host serves and what the diagnostics say of an action are both read here.
    internal static IEnumerable<RDWebAction> Actions(ModuleParseResult parse, string moduleName, Func<string, bool>? isProgramType = null)
    {
        if (parse.SyntaxTree is not { } module
            || parse.GetModuleAnnotations(RDWebAnnotations.Catalogue).FirstOrDefault(annotation => annotation.IsNamed(RDWebAnnotations.Controller)) is not { } controller)
        {
            yield break;
        }

        var controllerRoute = RDWebAnnotationArguments.TextOf(controller, "Route");

        // a '@KeptMachine whose key does not match its declaration is refused by the host (Read); for the diagnostics, it names an empty key, which no route
        // parameter has, so that each endpoint of the module refuses it.
        var keptMachineKey = parse.GetModuleAnnotations(RDWebAnnotations.Catalogue).FirstOrDefault(annotation => annotation.IsNamed(RDWebAnnotations.KeptMachine)) is { } kept
            ? RDWebAnnotationArguments.TextOf(kept, "Key") ?? string.Empty
            : null;
        var controllerDescription = parse.GetModuleDescription();
        var controllerAnnotations = parse.GetModuleAnnotations(RDWebAnnotations.Catalogue);
        foreach (var procedure in module.Children.OfType<MemberDeclarationNode>().Where(IsPublicProcedure))
        {
            var annotations = parse.GetAnnotations(procedure, RDWebAnnotations.Catalogue);
            var methods = annotations.Where(annotation => RDWebAnnotations.HttpMethodOf(annotation.Name) is not null).ToImmutableArray();
            if (methods.Length > 0)
            {
                var body = annotations.FirstOrDefault(annotation => annotation.IsNamed(RDWebAnnotations.FromBody)) is { } fromBody
                    ? RDWebAnnotationArguments.TextOf(fromBody, "Parameter")
                    : null;
                var makesMachine = annotations.Any(annotation => annotation.IsNamed(RDWebAnnotations.NewMachine));
                var both = controllerAnnotations.Concat(annotations).ToArray();
                yield return new RDWebAction(moduleName, controllerRoute, procedure, methods, body, keptMachineKey, makesMachine, isProgramType,
                    parse.GetMemberDescription(procedure.Name), controllerDescription,
                    [.. both.Where(annotation => annotation.IsNamed(RDWebAnnotations.Authorize))],
                    both.Any(annotation => annotation.IsNamed(RDWebAnnotations.AllowAnonymous)), [.. annotations]) { Module = module };
            }
        }
    }

    private static bool IsPublicProcedure(MemberDeclarationNode member)
        => member.MemberKind is MemberKind.Procedure or MemberKind.Function
            && member.AccessModifier is AccessModifier.Implicit or AccessModifier.Public or AccessModifier.Global;
}
