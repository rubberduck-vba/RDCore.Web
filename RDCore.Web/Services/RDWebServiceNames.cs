using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.Web.Hosting;

namespace RDCore.Web.Services;

// whether what a registration names gives the service it is registered for, as its declarations say it.
internal enum RDWebServiceFit
{
    Fits,
    DoesNotFit,
    NotKnown,
}

// what the texts of a registration name: AddScoped "IClock", "SystemClock" or "IClock", "Factories.Clock". The host makes the services by these rules, and
// the editor reports a registration by the same ones.
internal static class RDWebServiceNames
{
    // the name of a service, or of any type: the last part of what is written, as a parameter's declared type names it (Shop.IPrices is IPrices).
    public static string LastPartOf(string written) => written[(written.LastIndexOf('.') + 1)..];

    // a name with a dot is a function's, Module.Function; one without is a class's.
    public static bool IsOfFunction(string factory) => factory.Contains('.');

    // the class module of the program that has the name.
    public static RDWebProgramModule? ClassOf(IEnumerable<RDWebProgramModule> modules, string name)
        => modules.FirstOrDefault(module => module.IsClass && string.Equals(module.Name, name, StringComparison.OrdinalIgnoreCase));

    // the public function of a standard module of the program that is written Module.Function.
    public static (RDWebProgramModule Module, MemberDeclarationNode Function)? FunctionOf(IEnumerable<RDWebProgramModule> modules, string factory)
        => factory.LastIndexOf('.') is var dot and > 0
            && modules.FirstOrDefault(each => !each.IsClass && string.Equals(each.Name, factory[..dot], StringComparison.OrdinalIgnoreCase)) is { } module
            && module.PublicFunction(factory[(dot + 1)..]) is { } function
                ? (module, function)
                : null;

    // whether a class is the type a service is named after: the class of that name, or one that names it in an Implements statement.
    public static bool IsOfType(ModuleNode module, string moduleName, string service)
        => IsNamed(moduleName, service) || module.GetImplementedInterfaceNames().Any(implemented => IsNamed(implemented, service));

    // whether an object of a class can hold a value from one call to the next: the class has a variable of its own (WithEvents included), a Static local
    // or a Static procedure. An object of a class with none is the same as any other of the class.
    public static bool HoldsState(ModuleNode module)
        => module.Children.Any(declared => declared is VariableDeclarationNode)
            || module.Descendants().Any(declared => declared is VariableDeclarationNode { IsStatic: true } or MemberDeclarationNode { IsStatic: true });

    // the class of the program a function is declared to return. None when the declaration does not say: As Object or As Variant, no type, an array, a type
    // the program does not declare or that is written with its project's name, or a function that is declared more than once, in the branches of an #If.
    public static RDWebProgramModule? ReturnedClassOf(IEnumerable<RDWebProgramModule> modules, RDWebProgramModule module, MemberDeclarationNode function)
        => function is { TypeHint: null, HeaderAlternatives.IsDefaultOrEmpty: true }
            && module.SyntaxTree!.Children.OfType<MemberDeclarationNode>()
                .Count(member => string.Equals(member.Name, function.Name, StringComparison.OrdinalIgnoreCase)) == 1
            && function.Children.OfType<AsTypeExpressionNode>().FirstOrDefault() is { QualifierName: null, IsArrayDef: false, FixedLength: null } returns
                ? ClassOf(modules, returns.TypeName)
                : null;

    // whether an object that is declared as a class of the program gives a service. It does when the class is the service's type. When it is not, the object
    // may still be of a class that is both, which its declaration does not say.
    public static RDWebServiceFit FitOf(IEnumerable<RDWebProgramModule> modules, RDWebProgramModule declared, string service)
        => IsOfType(declared.SyntaxTree!, declared.Name, service) ? RDWebServiceFit.Fits
            : modules.Any(module => module.IsClass && IsOfType(module.SyntaxTree!, module.Name, declared.Name)
                && IsOfType(module.SyntaxTree!, module.Name, service)) ? RDWebServiceFit.NotKnown
            : RDWebServiceFit.DoesNotFit;

    // a name as an Implements statement writes it may be qualified with its project's name (RDWeb.IController): its last part is the type's own name.
    private static bool IsNamed(string written, string name)
        => string.Equals(written, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(LastPartOf(written), name, StringComparison.OrdinalIgnoreCase);
}
