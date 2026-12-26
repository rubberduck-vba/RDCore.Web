using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.Types;
using RDCore.Web.Services;

namespace RDCore.Web.Endpoints;

// the declared type of a procedure's parameter, as its declaration writes it: what the host binds it from, and which service it is given.
internal static class RDWebParameters
{
    // the library's class an action or a factory declares a parameter as to be given the request (RDWeb.RequestContext).
    public const string RequestContext = "RequestContext";

    // the library's class an action or a factory declares a parameter as to be given the host's configuration (RDWeb.Configuration).
    public const string Configuration = "Configuration";

    // the library's name, as a type's qualifier writes it.
    public const string Library = "RDWeb";

    // the name of the object type a parameter of the module is declared as (As IOrderRepository, As RDWeb.RequestContext: its last part); null for a
    // parameter that is not of an object type: an array, a ParamArray, or one whose declared type is intrinsic, alone or as VBA's, and not Object.
    public static string? ObjectTypeOf(ModuleNode module, ParameterDeclarationNode parameter)
    {
        if (parameter.IsParamArray || parameter.IsArray)
        {
            return null;
        }

        var type = module.GetDeclaredTypeName(parameter);
        var unqualified = type.StartsWith("VBA.", StringComparison.OrdinalIgnoreCase) ? type["VBA.".Length..] : type;
        return IntrinsicVBTypes.IsIntrinsic(unqualified) && !string.Equals(unqualified, VBTypeNames.VBObject, StringComparison.OrdinalIgnoreCase)
            ? null
            : RDWebServiceNames.LastPartOf(type);
    }

    // whether a parameter takes one value of a query string, and never the text that joins several: any but a String and a Variant, by the type its module
    // writes for it. An Enum, a class or any other name is not one of the two, whatever it names.
    public static bool IsSingleValue(ParameterDeclarationNode parameter, ModuleNode module)
        => parameter.IsArray || parameter.IsParamArray
            || module.GetWrittenTypeName(parameter.Name, parameter.TypeHint, parameter.Children.OfType<AsTypeExpressionNode>().FirstOrDefault()) is { } type
                && !string.Equals(type, "String", StringComparison.OrdinalIgnoreCase) && !string.Equals(type, "Variant", StringComparison.OrdinalIgnoreCase);

    // whether a parameter is declared as the library's RequestContext: As RDWeb.RequestContext, or As RequestContext when the program has no type of
    // its own that the name alone names there, which isProgramType says (ProgramTypesOf).
    public static bool IsRequestContext(ParameterDeclarationNode parameter, Func<string, bool> isProgramType)
        => IsDeclaredAs(parameter, RequestContext, isProgramType);

    // whether a parameter is declared as the library's Configuration: named as IsRequestContext has it.
    public static bool IsConfiguration(ParameterDeclarationNode parameter, Func<string, bool> isProgramType)
        => IsDeclaredAs(parameter, Configuration, isProgramType);

    // the type a parameter is declared as by a name alone that is one of those two: As RequestContext, As Configuration. Whose it is, the declaration doesn't
    // say. Null for any other parameter.
    public static string? UnqualifiedLibraryNameOf(ParameterDeclarationNode parameter)
        => DeclaredTypeOf(parameter) is { QualifierName: null } declared && (IsNamed(declared, RequestContext) || IsNamed(declared, Configuration))
            ? declared.TypeName
            : null;

    // whether a name alone, written as a type in the module, is the program's own: a module's, or a type the module itself declares. RDCore binds the name to
    // a library's class before a type of another module.
    public static Func<string, bool> ProgramTypesOf(IReadOnlySet<string> moduleNames, ModuleNode? module)
        => name => moduleNames.Contains(name) || module?.DeclaresType(name) == true;

    private static bool IsDeclaredAs(ParameterDeclarationNode parameter, string name, Func<string, bool> isProgramType)
        => DeclaredTypeOf(parameter) is { } declared && IsLibraryClass(declared, name, isProgramType);

    // the As clause of a parameter that is neither an array nor a ParamArray.
    private static AsTypeExpressionNode? DeclaredTypeOf(ParameterDeclarationNode parameter)
        => parameter is { IsArray: false, IsParamArray: false }
            && parameter.Children.OfType<AsTypeExpressionNode>().FirstOrDefault() is { IsArrayDef: false, FixedLength: null } declared
                ? declared
                : null;

    // whether a Function is declared as the library's Result, whose status and body are the response's when the request is dispatched: As RDWeb.Result,
    // or As Result when that name alone names no type of the program's own.
    public static bool ReturnsResult(MemberDeclarationNode procedure, Func<string, bool> isProgramType)
        => procedure.MemberKind is MemberKind.Function
            && procedure.Children.OfType<AsTypeExpressionNode>().FirstOrDefault() is { IsArrayDef: false, FixedLength: null } declared
            && IsLibraryClass(declared, Result, isProgramType);

    // the library's class an action returns to answer with a status of its own (RDWeb.Result).
    public const string Result = "Result";

    // whether a type is written as a class of the library: with the library's name, or alone when that names no type of the program's own.
    private static bool IsLibraryClass(AsTypeExpressionNode declared, string name, Func<string, bool> isProgramType)
        => IsNamed(declared, name)
            && (declared.QualifierName is null
                ? !isProgramType(declared.TypeName)
                : string.Equals(declared.QualifierName, Library, StringComparison.OrdinalIgnoreCase));

    private static bool IsNamed(AsTypeExpressionNode declared, string name) => string.Equals(declared.TypeName, name, StringComparison.OrdinalIgnoreCase);
}
