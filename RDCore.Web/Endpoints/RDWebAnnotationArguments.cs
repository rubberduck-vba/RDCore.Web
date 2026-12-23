using RDCore.SDK.Extensibility.Annotations;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.Web.Hosting;
using System.Globalization;

namespace RDCore.Web.Endpoints;

// the arguments of RDWeb's annotations, as the SDK reads them against their declarations (RDWebAnnotationDeclarations): a name is read as its text, and an
// argument past the last parameter is ignored. The host refuses to start on an annotation it reads whose arguments the SDK finds in error
// (Refusal), rather than read one as left out; the diagnostics read only valid ones, and never throw.
internal static class RDWebAnnotationArguments
{
    // the text of a parameter of an annotation whose arguments are valid; null when the parameter is optional and left out, or when they are not valid,
    // which the host refuses before it serves anything.
    public static string? TextOf(AnnotationTriviaNode annotation, string parameter)
        => RDWebAnnotations.Catalogue.Bind(annotation) is { IsValid: true } bound ? bound.ArgumentOf(parameter)?.Text : null;

    // the startup error of the first annotation whose leftover text names one of RDWeb's, whoever declares the annotation; none when no text does. Nothing
    // reads an annotation there: an '@Authorize would leave its endpoint open. It is asked before Refusal, whose message says to write a colon, which
    // hides the annotation the text names.
    public static RDWebStartupException? Unread(IEnumerable<AnnotationTriviaNode> annotations, string moduleName)
    {
        foreach (var annotation in annotations)
        {
            if (annotation.Leftover is { } leftover && leftover.Names.FirstOrDefault(name => RDWebAnnotations.Catalogue.Find(name) is not null) is { } unread)
            {
                return new RDWebStartupException(string.Format(CultureInfo.CurrentUICulture, RDWebResources.Startup_AnnotationNotRead, annotation.Name,
                    moduleName, leftover.Range.Start.Line + 1, unread));
            }
        }

        return null;
    }

    // the startup error of the first of RDWeb's annotations whose arguments are in error (BoundAnnotation.Errors): where it is written, and each error;
    // none when every one is valid. owner is the module, or the procedure, the annotations are written on.
    public static RDWebStartupException? Refusal(IEnumerable<AnnotationTriviaNode> annotations, string owner)
    {
        foreach (var annotation in annotations)
        {
            if (RDWebAnnotations.Catalogue.Bind(annotation) is { IsValid: false } bound)
            {
                return new RDWebStartupException(string.Format(CultureInfo.CurrentUICulture, RDWebResources.Startup_AnnotationArguments, annotation.Name, owner,
                    bound.Errors[0].Range.Start.Line + 1, string.Join("; ", bound.Errors.Select(DescriptionOf))));
            }
        }

        return null;
    }

    // an error is an argument missing, text left over after the annotation, which is no parameter's, or an argument not written as its parameter takes it.
    private static string DescriptionOf(AnnotationArgumentMismatch error) => error.Kind switch
    {
        AnnotationArgumentMismatchKind.Missing => string.Format(CultureInfo.CurrentUICulture, RDWebResources.Annotation_ArgumentMissing, error.Parameter!.Name),
        AnnotationArgumentMismatchKind.LeftoverText => RDWebResources.Annotation_LeftoverText,
        _ => string.Format(CultureInfo.CurrentUICulture, RDWebResources.Annotation_ArgumentOfWrongKind, error.Parameter!.Name, error.Parameter.Takes),
    };
}
