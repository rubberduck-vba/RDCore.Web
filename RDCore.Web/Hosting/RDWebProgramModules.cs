using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Workspace;

namespace RDCore.Web.Hosting;

// a module of a program, as its document names it, with its kind and its parse.
internal sealed record class RDWebProgramModule(string Name, ModuleType Kind, ModuleParseResult Parse)
{
    public ModuleNode? SyntaxTree => Parse.SyntaxTree;

    public bool IsClass => Kind is ModuleType.ClassModule;

    // a public function of the module (MS-VBAL §5.3.1.1: no access modifier is Public), by its name in any case.
    public MemberDeclarationNode? PublicFunction(string name) => PublicMember(name, MemberKind.Function);

    // a public Sub of the module, by its name in any case.
    public MemberDeclarationNode? PublicSub(string name) => PublicMember(name, MemberKind.Procedure);

    private MemberDeclarationNode? PublicMember(string name, MemberKind kind)
        => SyntaxTree?.Children.OfType<MemberDeclarationNode>().FirstOrDefault(member => member.MemberKind == kind
            && member.AccessModifier is AccessModifier.Implicit or AccessModifier.Public or AccessModifier.Global
            && string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase));
}

internal static class RDWebProgramModules
{
    // every module of the program's documents: each file's own, and the module of each of its blocks, a block's kind its keyword's and a file's its path's.
    public static IReadOnlyList<RDWebProgramModule> Of(IComposedProgram program)
        => [.. program.Documents.SelectMany(document => document.ModuleUris.Select(uri => ModuleOf(document, uri)).OfType<RDWebProgramModule>())];

    private static RDWebProgramModule? ModuleOf(RDCoreDocument document, Uri uri)
    {
        if (document.ParseOf(uri) is not { SyntaxTree: not null } parse || document.NameOf(uri) is not { } name)
        {
            return null;
        }

        var kind = document.Parse.BlockModules.FirstOrDefault(block => block.Uri == uri) is { } block
            ? block.Kind
            : ModuleKinds.Of(super: null, HeaderOf(parse), document.File.IsFile ? document.File.LocalPath : document.File.AbsolutePath);
        return new RDWebProgramModule(name, kind, parse);
    }

    // the text of a module's file header (its VERSION line first), which tells a class module from a standard one; null for a module that has none. The
    // composed program keeps each module's parse, not its text.
    private static string? HeaderOf(ModuleParseResult parse)
        => parse.Trivia.OfType<ModuleHeaderTriviaNode>().Select(header => header.Source).ToArray() is { Length: > 0 } parts
            ? string.Join(Environment.NewLine, parts)
            : null;
}
