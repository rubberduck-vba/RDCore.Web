using RDCore.SDK.Extensibility.Annotations;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.Source;
using RDCore.Web.Hosting;
using System.Globalization;

namespace RDCore.Web.Endpoints;

// an '@Authorize that is malformed, that protects no endpoint or less than it seems to, that the controller's '@AllowAnonymous cancels, or that is named where
// nothing reads it, in a module that serves an endpoint (RDW00009): the module it is written in, where, and why it is illegal. The host refuses to start on
// one (RDWebEndpointReader.Read), and the editor reports each (IllegalAuthorizeAnalyzer, IllegalAuthorizeInFileOfBlocksAnalyzer): all ask here. A name that
// is not '@Authorize's, such as '@Authorise, is another annotation's, and none of this.
internal sealed record class RDWebIllegalAuthorize(string ModuleName, SourceRange Range, string Reason)
{
    // the startup error of the annotation: the module, the line and the reason, which has the annotation as it is written.
    public RDWebStartupException Refusal => new(Format(RDWebResources.Startup_IllegalAuthorize, ModuleName, Range.Start.Line + 1, Reason));

    // every illegal '@Authorize of a module. blocks are the parses of the blocks of its file, for a file's own module (RDCoreDocument.ParseOf): what is
    // written outside the blocks is the file's own module's, on a block's header line too, and it protects no endpoint of theirs.
    public static IEnumerable<RDWebIllegalAuthorize> Of(ModuleParseResult parse, string moduleName, IEnumerable<ModuleParseResult>? blocks = null)
    {
        var actions = RDWebEndpointReader.Actions(parse, moduleName).ToArray();
        var headers = (blocks ?? []).Where(block => RDWebEndpointReader.Actions(block, moduleName).Any()).Select(block => block.BlockRange?.Start.Line)
            .ToHashSet();
        if (actions.Length == 0 && headers.Count == 0)
        {
            yield break;
        }

        // the annotations of the controller and of each procedure that serves an endpoint, by reference, as the SDK keeps them.
        var protecting = new HashSet<AnnotationTriviaNode>(ReferenceEqualityComparer.Instance);
        if (actions.Length > 0)
        {
            protecting.UnionWith(parse.GetModuleAnnotations(RDWebAnnotations.Catalogue));
            protecting.UnionWith(actions.SelectMany(action => action.Written));
        }

        // an action's annotations are beside the controller's when the comment lines directly above it also hold the module's '@Controller: a catalogue that
        // declares nothing gives every annotation written there.
        var ofModule = new HashSet<AnnotationTriviaNode>(parse.GetModuleAnnotations(RDWebAnnotations.Catalogue), ReferenceEqualityComparer.Instance);
        var besideController = new HashSet<AnnotationTriviaNode>(
            actions.Where(action => parse.GetAnnotations(action.Procedure, NothingDeclared)
                    .Any(above => above.IsNamed(RDWebAnnotations.Controller) && ofModule.Contains(above)))
                .SelectMany(action => action.Written),
            ReferenceEqualityComparer.Instance);
        var isAnonymous = ofModule.Any(annotation => annotation.IsNamed(RDWebAnnotations.AllowAnonymous));

        var leftovers = new HashSet<SourceRange>();
        foreach (var annotation in parse.Trivia.OfType<AnnotationTriviaNode>())
        {
            var range = annotation.SourceLocation.Range;
            var reason = IsMalformed(annotation.Name) ? RDWebResources.IllegalAuthorize_MalformedName
                : !annotation.IsNamed(RDWebAnnotations.Authorize) ? null
                : IsPolicyLeftOut(annotation) ? RDWebResources.IllegalAuthorize_PolicyLeftOut
                : !protecting.Contains(annotation) || headers.Contains(range.Start.Line) ? RDWebResources.IllegalAuthorize_ProtectsNothing
                : besideController.Contains(annotation) ? RDWebResources.IllegalAuthorize_BesideController
                : isAnonymous ? RDWebResources.IllegalAuthorize_Cancelled
                : null;
            if (reason is not null)
            {
                yield return new(moduleName, range, Format(reason, annotation.Name));
            }

            // the text left over is the line's, and each annotation of the line has it: it is reported once.
            if (annotation.Leftover is { } leftover && leftover.Names.Contains(RDWebAnnotations.Authorize, StringComparer.OrdinalIgnoreCase)
                && leftovers.Add(leftover.Range))
            {
                yield return new(moduleName, leftover.Range, Format(RDWebResources.IllegalAuthorize_Named, annotation.Name));
            }
        }
    }

    private static readonly AnnotationCatalogue NothingDeclared = new([]);

    // '@Authorize$ or '@[Authorize]: the annotation's name once one trailing type character, then one pair of brackets, are taken off.
    private static bool IsMalformed(string name)
    {
        var bare = name is [.. var typed, '%' or '&' or '^' or '!' or '#' or '@' or '$'] ? typed : name;
        bare = bare is ['[', .. var bracketed, ']'] ? bracketed : bare;
        return bare.Length < name.Length && string.Equals(bare, RDWebAnnotations.Authorize, StringComparison.OrdinalIgnoreCase);
    }

    // '@Authorize , "Admins" or '@Authorize("", "Admins"): an argument after a policy left out or blank, which would let any signed-in user in. The arguments
    // of one in error are the host's to refuse (RDWebAnnotationArguments.Refusal).
    private static bool IsPolicyLeftOut(AnnotationTriviaNode annotation)
        => RDWebAnnotations.Catalogue.Bind(annotation) is { IsValid: true } bound
            && bound.Mismatches.Any(mismatch => mismatch.Kind is AnnotationArgumentMismatchKind.Superfluous)
            && string.IsNullOrWhiteSpace(bound.ArgumentOf("Policy")?.Text);

    private static string Format(string format, params object[] arguments) => string.Format(CultureInfo.CurrentUICulture, format, arguments);
}
