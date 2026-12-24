using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Annotations;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Workspace;
using RDCore.Web.Endpoints;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// <c>RDW00008</c> (<see cref="RDWebDiagnostics.MalformedKeptMachineKey"/>): a <c>'@KeptMachine</c> whose key is left out or written as something other than
/// a name or a string literal, such as a number, or that text follows with no colon.
/// </summary>
/// <remarks>
/// The key names the route parameter whose value keys the controller's machines (<c>'@KeptMachine game</c>, <c>'@KeptMachine("game")</c>). The host
/// refuses to start on a controller whose key does not match the annotation's declaration; this reports it in the editor first, as an error: at the
/// annotation when the key is left out, at the argument when it is of the wrong kind, and at the text left over. The annotation is read
/// against its declaration by the SDK, in the module of the file and in each of its blocks. The message says to write a colon before a comment, except where
/// the text left over names an annotation, which a colon would make a part of the comment.
/// </remarks>
public sealed class MalformedKeptMachineKeyAnalyzer : IModuleAnalyzer
{
    /// <inheritdoc/>
    public IReadOnlyList<RDCoreDiagnosticCode> Codes => [RDWebDiagnostics.MalformedKeptMachineKey];

    /// <inheritdoc/>
    public IEnumerable<AnalyzerFinding> Analyze(ModuleAnalysisContext context)
    {
        var document = new RDCoreDocument(context.Document, context.ParseResult);
        foreach (var uri in document.ModuleUris)
        {
            if (document.ParseOf(uri) is not { } parse)
            {
                continue;
            }

            foreach (var kept in parse.GetModuleAnnotations(RDWebAnnotations.Catalogue).Where(annotation => annotation.IsNamed(RDWebAnnotations.KeptMachine)))
            {
                foreach (var mismatch in RDWebAnnotations.Catalogue.Bind(kept)!.Errors)
                {
                    var namesAnnotation = mismatch.Kind is AnnotationArgumentMismatchKind.LeftoverText && kept.Leftover is { Names.IsEmpty: false };
                    yield return new AnalyzerFinding(RDWebDiagnostics.MalformedKeptMachineKey, mismatch.Range, DiagnosticSeverity.Error,
                        namesAnnotation ? RDWebResources.MalformedKeptMachineKey_NamesAnnotation : RDWebResources.MalformedKeptMachineKey_Message);
                }
            }
        }
    }
}
