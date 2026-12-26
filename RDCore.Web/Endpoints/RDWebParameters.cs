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

    // whether a parameter is declared as the library's RequestContext: As RDWeb.RequestContext, or As RequestContext when the program has no module of
    // that name of its own, which an unqualified name would name first.
    public static bool IsRequestContext(ParameterDeclarationNode parameter, Func<string, bool> isProgramModule)
        => IsDeclaredAs(parameter, RequestContext, isProgramModule);

    // whether a parameter is declared as the library's Configuration: named as IsRequestContext has it.
    public static bool IsConfiguration(ParameterDeclarationNode parameter, Func<string, bool> isProgramModule)
        => IsDeclaredAs(parameter, Configuration, isProgramModule);

    private static bool IsDeclaredAs(ParameterDeclarationNode parameter, string name, Func<string, bool> isProgramModule)
        => parameter is { IsArray: false, IsParamArray: false }
            && parameter.Children.OfType<AsTypeExpressionNode>().FirstOrDefault() is { IsArrayDef: false, FixedLength: null } declared
            && IsLibraryClass(declared, name, isProgramModule);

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
