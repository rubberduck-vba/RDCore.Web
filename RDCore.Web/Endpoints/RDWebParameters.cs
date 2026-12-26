using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;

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

    // the intrinsic types of MS-VBAL §2.1, as a declaration names them.
    private static readonly HashSet<string> IntrinsicTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Boolean", "Byte", "Integer", "Long", "LongLong", "LongPtr", "Single", "Double", "Currency", "Decimal", "Date", "String", "Variant", "Any",
    };

    // the name of the object type a parameter is declared as (As IOrderRepository, As RDWeb.RequestContext: its last part); null for a parameter that is
    // not of an object type: one declared with no As clause, a type hint or an intrinsic type, an array, or a ParamArray.
    public static string? ObjectTypeOf(ParameterDeclarationNode parameter)
    {
        if (parameter.IsParamArray || parameter.IsArray || parameter.TypeHint is not null
            || parameter.Children.OfType<AsTypeExpressionNode>().FirstOrDefault() is not { IsArrayDef: false, FixedLength: null } declared)
        {
            return null;
        }

        var isVba = declared.QualifierName is null || string.Equals(declared.QualifierName, "VBA", StringComparison.OrdinalIgnoreCase);
        return IntrinsicTypes.Contains(declared.TypeName) && isVba ? null : declared.TypeName;
    }

    // whether a parameter takes one value of a query string, and never the text that joins several: any but a String and a Variant, by the type its module
    // writes for it. An Enum, a class or any other name is not one of the two, whatever it names.
    public static bool IsSingleValue(ParameterDeclarationNode parameter, ModuleNode module)
        => parameter.IsArray || parameter.IsParamArray
            || module.GetWrittenTypeName(parameter.Name, parameter.TypeHint, parameter.Children.OfType<AsTypeExpressionNode>().FirstOrDefault()) is { } type
                && !string.Equals(type, "String", StringComparison.OrdinalIgnoreCase) && !string.Equals(type, "Variant", StringComparison.OrdinalIgnoreCase);

    // whether a parameter is declared as the library's RequestContext: As RDWeb.RequestContext, or As RequestContext when the program has no module of
    // that name of its own, which an unqualified name would name first.
    public static bool IsRequestContext(ParameterDeclarationNode parameter, Func<string, bool> isProgramModule)
        => IsDeclaredAs(parameter, RequestContext, isProgramModule);

    // whether a parameter is declared as the library's Configuration: named as IsRequestContext has it.
    public static bool IsConfiguration(ParameterDeclarationNode parameter, Func<string, bool> isProgramModule)
        => IsDeclaredAs(parameter, Configuration, isProgramModule);

    private static bool IsDeclaredAs(ParameterDeclarationNode parameter, string name, Func<string, bool> isProgramModule)
        => ObjectTypeOf(parameter) is not null && IsLibraryClass(parameter.Children.OfType<AsTypeExpressionNode>().First(), name, isProgramModule);

    // whether a Function is declared as the library's Result, whose status and body are the response's when the request is dispatched: As RDWeb.Result,
    // or As Result when the program has no module of that name of its own.
    public static bool ReturnsResult(MemberDeclarationNode procedure, Func<string, bool> isProgramModule)
        => procedure.MemberKind is MemberKind.Function
            && procedure.Children.OfType<AsTypeExpressionNode>().FirstOrDefault() is { IsArrayDef: false, FixedLength: null } declared
            && IsLibraryClass(declared, Result, isProgramModule);

    // the library's class an action returns to answer with a status of its own (RDWeb.Result).
    public const string Result = "Result";

    // whether a type is written as a class of the library: with the library's name, or alone when the program has no module of that name of its own.
    private static bool IsLibraryClass(AsTypeExpressionNode declared, string name, Func<string, bool> isProgramModule)
        => string.Equals(declared.TypeName, name, StringComparison.OrdinalIgnoreCase)
            && (declared.QualifierName is null
                ? !isProgramModule(declared.TypeName)
                : string.Equals(declared.QualifierName, Library, StringComparison.OrdinalIgnoreCase));
}
