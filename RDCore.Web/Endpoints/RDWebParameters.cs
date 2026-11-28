using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;

namespace RDCore.Web.Endpoints;

// the declared type of a procedure's parameter, as its declaration writes it: what the host binds it from, and which service it is given.
internal static class RDWebParameters
{
    // the library's class an action or a factory declares a parameter as to be given the request (RDWeb.RequestContext).
    public const string RequestContext = "RequestContext";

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

    // whether a parameter is declared as the library's RequestContext: As RDWeb.RequestContext, or As RequestContext when the program has no module of
    // that name of its own, which an unqualified name would name first.
    public static bool IsRequestContext(ParameterDeclarationNode parameter, Func<string, bool> isProgramModule)
    {
        if (parameter.Children.OfType<AsTypeExpressionNode>().FirstOrDefault() is not { } declared || ObjectTypeOf(parameter) is null
            || !string.Equals(declared.TypeName, RequestContext, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return declared.QualifierName is null
            ? !isProgramModule(declared.TypeName)
            : string.Equals(declared.QualifierName, Library, StringComparison.OrdinalIgnoreCase);
    }
}
