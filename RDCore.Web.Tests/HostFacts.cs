using RDCore.SDK.Model;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Symbols;
using RDCore.SDK.Model.Symbols.Abstract;
using RDCore.SDK.Model.Types;
using RDCore.SDK.Model.Types.Abstract;
using RDCore.SDK.Model.Types.Complex;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Semantics;

namespace RDCore.Web.Tests;

// what the host states of the parameters of a module, made as the host makes it: from the type each one's declaration is bound to.
internal static class HostFacts
{
    private static readonly Uri Root = new("file:///c:/app/");

    // the module of a class of the program, with its public members.
    public static VBClassModuleSymbol ProgramClass(string name, params VBTypeMemberSymbol[] members)
        => new(Root, Root, name) { DefaultInterfaceMembers = [.. members] };

    // the type that a name is bound to: "class", "Enum" or "Type" of the program, "library" for a class of RDWeb's, or "unresolved".
    public static VBType Bound(string name, string to) => to switch
    {
        "class" => VBClassType.FromClassModule(ProgramClass(name)),
        "library" => VBClassType.FromClassModule((VBClassModuleSymbol)ProgramClass(name).With(SymbolProperties.Library, "RDWeb")),
        "Enum" => new VBEnumType(ProgramClass(name)),
        "Type" => new VBUserDefinedType(ProgramClass(name), []),
        "unresolved" => new VBUnknownType(),
        _ => throw new ArgumentOutOfRangeException(nameof(to), to, null),
    };

    // the fact of a parameter declared at a place, of that type.
    public static DeclarationFact Parameter(string name, SourceLocation location, VBType type)
    {
        var (kind, isArray) = DeclaredTypeKinds.Of(type);
        var symbol = new SemanticId(new UriBuilder(location.Uri) { Fragment = name }.Uri);
        return new(symbol, name, DeclarationKind.Parameter, AccessModifier.Public, false, location, null)
        {
            TypeKind = kind, IsArray = isArray, DeclaredClasses = DeclaredClassFact.Of(type, declared => declared.Symbol),
        };
    }

    public static ModuleSemanticsDto Module(Uri module, params DeclarationFact[] declarations)
        => ModuleSemanticsDto.From(new ModuleSemanticModel(module, [], []) { Declarations = [.. declarations] });
}
