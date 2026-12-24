using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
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

    // whether the module has a procedure of the name, in any case, whatever its kind and its access.
    public bool HasProcedure(string name)
        => SyntaxTree!.Children.OfType<MemberDeclarationNode>().Any(member => string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase));

    private MemberDeclarationNode? PublicMember(string name, MemberKind kind)
        => SyntaxTree?.Children.OfType<MemberDeclarationNode>().FirstOrDefault(member => member.MemberKind == kind
            && member.AccessModifier is AccessModifier.Implicit or AccessModifier.Public or AccessModifier.Global
            && string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase));
}

internal static class RDWebProgramModules
{
    // every module of the program's documents: each file's own, and the module of each of its blocks, with the kind its document says it is.
    public static IReadOnlyList<RDWebProgramModule> Of(IComposedProgram program)
        => [.. program.Documents.SelectMany(document => document.ModuleUris.Select(uri => ModuleOf(document, uri)).OfType<RDWebProgramModule>())];

    private static RDWebProgramModule? ModuleOf(RDCoreDocument document, Uri uri)
        => document.ParseOf(uri) is { SyntaxTree: not null } parse && document.NameOf(uri) is { } name && document.KindOf(uri) is { } kind
            ? new RDWebProgramModule(name, kind, parse)
            : null;
}
