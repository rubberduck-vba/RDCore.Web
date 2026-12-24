using RDCore.SDK.Extensibility.Annotations;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Workspace;
using RDCore.Web.Hosting;
using System.Globalization;

namespace RDCore.Web.Endpoints;

// an '@Authorize that is malformed, misplaced or named where nothing reads it, in a module that serves an endpoint (RDW00009): the module it would protect,
// where it is written, and why it is illegal. The host refuses to start on one (RDWebEndpointReader.Read), and the editor reports each
// (IllegalAuthorizeAnalyzer): both ask here. A name that is not '@Authorize's, such as '@Authorise, is another annotation's, and none of this.
internal sealed record class RDWebIllegalAuthorize(string ModuleName, SourceRange Range, string Reason)
{
    // the startup error of the annotation: the module, the line and the reason, which has the annotation as it is written.
    public RDWebStartupException Refusal => new(Format(RDWebResources.Startup_IllegalAuthorize, ModuleName, Range.Start.Line + 1, Reason));

    // every illegal '@Authorize of a file: of its own module, and of each of its blocks'.
    public static IEnumerable<RDWebIllegalAuthorize> Of(RDCoreDocument document)
        => document.ModuleUris.SelectMany(module => document.ParseOf(module) is { } parse && document.NameOf(module) is { } name
            ? Of(parse, name, module == document.File ? document : null)
            : []);

    // every illegal '@Authorize of a module. file is the document of a file's own module, and null for the module of a block: the file's own module has what is
    // written on the header line of a block, or above it with a blank line between, where an '@Authorize leaves the block's endpoints open.
    public static IEnumerable<RDWebIllegalAuthorize> Of(ModuleParseResult parse, string moduleName, RDCoreDocument? file)
    {
        var serves = RDWebEndpointReader.Actions(parse, moduleName).Any();
        var attached = Attached(parse);
        var leftovers = new HashSet<SourceRange>();
        foreach (var annotation in parse.Trivia.OfType<AnnotationTriviaNode>())
        {
            var block = file is null ? null : ServingBlockBelow(file, annotation);
            if (!serves && block is null)
            {
                continue;
            }

            var reason = IsMalformed(annotation.Name) ? RDWebResources.IllegalAuthorize_MalformedName
                : !annotation.IsNamed(RDWebAnnotations.Authorize) ? null
                : IsPolicyLeftOut(annotation) ? RDWebResources.IllegalAuthorize_PolicyLeftOut
                : block is not null || !attached.Contains(annotation) ? RDWebResources.IllegalAuthorize_Unattached
                : null;
            if (reason is not null)
            {
                yield return new(block ?? moduleName, annotation.SourceLocation.Range, Format(reason, annotation.Name));
            }

            // the text left over is the line's, and each annotation of the line has it: it is reported once.
            if (annotation.Leftover is { } leftover && leftover.Names.Contains(RDWebAnnotations.Authorize, StringComparer.OrdinalIgnoreCase)
                && leftovers.Add(leftover.Range))
            {
                yield return new(block ?? moduleName, leftover.Range, Format(RDWebResources.IllegalAuthorize_Named, annotation.Name));
            }
        }
    }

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

    // the annotations bound to the module or to a declaration of it, each by reference, as the SDK keeps them.
    private static HashSet<AnnotationTriviaNode> Attached(ModuleParseResult parse)
        => new(parse.GetModuleAnnotations(RDWebAnnotations.Catalogue)
            .Concat((parse.SyntaxTree?.Children ?? []).SelectMany(child => parse.GetAnnotations(child, RDWebAnnotations.Catalogue))),
            ReferenceEqualityComparer.Instance);

    // the name of the block whose header an annotation of the file's own module is written on, or above with no code of the file's own between, when that
    // block serves an endpoint.
    private static string? ServingBlockBelow(RDCoreDocument file, AnnotationTriviaNode annotation)
    {
        var line = annotation.SourceLocation.Range.Start.Line;
        if (file.Parse.BlockModules.Where(block => block.Range.Start.Line >= line).MinBy(block => block.Range.Start.Line) is not { } below)
        {
            return null;
        }

        // a procedure the annotation is written in ends between them, if nothing in it does.
        bool IsBetween(SourcePosition position) => position.Line > line && position.Line < below.Range.Start.Line;
        var isCodeBetween = file.Parse.SyntaxTree?.Descendants()
            .Any(node => IsBetween(node.SourceLocation.Range.Start) || IsBetween(node.SourceLocation.Range.End)) ?? false;
        return !isCodeBetween && file.ParseOf(below.Uri) is { } parse && RDWebEndpointReader.Actions(parse, below.Name).Any() ? below.Name : null;
    }

    private static string Format(string format, params object[] arguments) => string.Format(CultureInfo.CurrentUICulture, format, arguments);
}
