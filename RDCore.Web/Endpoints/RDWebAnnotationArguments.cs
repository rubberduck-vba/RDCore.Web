using RDCore.SDK.Extensibility.Annotations;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.Web.Hosting;
using System.Globalization;

namespace RDCore.Web.Endpoints;

// the arguments of RDWeb's annotations, as the SDK reads them against their declarations (RDWebAnnotationDeclarations). The host refuses to start on an
// annotation it reads whose arguments do not match (Refusal), rather than read one as left out; the diagnostics read only those that match, and never
// throw.
internal static class RDWebAnnotationArguments
{
    // the text of a parameter of an annotation whose arguments match its declaration; null when the parameter is optional and left out, or when they do
    // not match, which the host refuses before it serves anything.
    public static string? TextOf(AnnotationTriviaNode annotation, string parameter)
        => RDWebAnnotations.Catalogue.Bind(annotation) is { IsValid: true } bound ? bound.ArgumentOf(parameter)?.Text : null;

    // the startup error of the first of RDWeb's annotations whose arguments do not match its declaration: where it is written, and each way they differ, as
    // the SDK reports them; none when every one matches. owner is the module, or the procedure, the annotations are written on.
    public static RDWebStartupException? Refusal(IEnumerable<AnnotationTriviaNode> annotations, string owner)
    {
        foreach (var annotation in annotations)
        {
            if (RDWebAnnotations.Catalogue.Bind(annotation) is { IsValid: false } bound)
            {
                return new RDWebStartupException(string.Format(CultureInfo.CurrentUICulture, RDWebResources.Startup_AnnotationArguments, annotation.Name, owner,
                    bound.Mismatches[0].Range.Start.Line + 1, string.Join("; ", bound.Mismatches.Select(DescriptionOf))));
            }
        }

        return null;
    }

    private static string DescriptionOf(AnnotationArgumentMismatch mismatch) => mismatch.Kind switch
    {
        AnnotationArgumentMismatchKind.Missing => string.Format(CultureInfo.CurrentUICulture, RDWebResources.Annotation_ArgumentMissing,
            mismatch.Parameter!.Name),
        AnnotationArgumentMismatchKind.Superfluous => RDWebResources.Annotation_ArgumentSuperfluous,
        _ => string.Format(CultureInfo.CurrentUICulture, RDWebResources.Annotation_ArgumentOfWrongKind, mismatch.Parameter!.Name, mismatch.Parameter.Takes),
    };
}
