using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.AST.Statements;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.SDK.Semantics;
using RDCore.Web.Hosting;
using RDCore.Web.Services;
using System.Collections.Immutable;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// <c>RDW00011</c> (<see cref="RDWebDiagnostics.UnmakeableServiceRegistration"/>): a call of <c>AddScoped</c>, <c>AddTransient</c> or <c>AddSingleton</c>
/// that provides no service: it names a class or a function that the program does not have, or one that does not give the service, or a class whose
/// <c>Create</c> has no default instance to run on; it does not name the service with text; or it gives <c>AddSingleton</c> an object of a class with
/// variables of its own.
/// </summary>
/// <remarks>
/// <para>
/// The call is known by its name: a call statement with two arguments, on an object or in a <c>With</c> block, of one of the three methods, in a program that
/// declares no member with one of their names. It is reported as a warning at the argument that is wrong.
/// </para>
/// <para>
/// What the declarations of the program do not settle is not reported: a call on a variable or a parameter that its procedure declares as something other than a
/// <c>ServiceCollection</c>; a name or a factory that is neither one string literal, nor the name of a class, nor, for <c>AddSingleton</c>, <c>New</c> and a
/// class; a function that returns <c>Object</c>, <c>Variant</c>, a type the program does not declare, or an interface that a class implements along with the
/// service; a call in a branch of an <c>#If</c> block; and anything in a project that references another project or has a module with a syntax error.
/// </para>
/// </remarks>
public sealed class ServiceRegistrationAnalyzer : IProjectModulesAnalyzer
{
    // the library's class a registration is made on.
    private const string CollectionClass = "ServiceCollection";

    private const string Singleton = "AddSingleton";

    private static readonly HashSet<string> Registrations = new(StringComparer.OrdinalIgnoreCase) { "AddScoped", "AddTransient", Singleton };

    /// <inheritdoc/>
    public IReadOnlyList<RDCoreDiagnosticCode> Codes => [RDWebDiagnostics.UnmakeableServiceRegistration];

    /// <inheritdoc/>
    public bool ReadsSemantics => false;

    /// <inheritdoc/>
    public IEnumerable<AnalyzerFinding> Analyze(ProjectModulesAnalysisContext context)
    {
        // the modules of a project it references are not among the context's: a class or a function may be one of theirs, and so may an AddScoped.
        if (context.Project.ProjectReferences.Any() || context.Modules.Any(module => !module.ParseResult.IsSuccess))
        {
            return [];
        }

        ImmutableArray<RDWebProgramModule> program =
            [.. context.Modules.Select(module => new RDWebProgramModule(module.ModuleName, module.ModuleKind, module.ParseResult))];
        if (program.SelectMany(module => module.SyntaxTree!.Children.OfType<MemberDeclarationNode>()).Any(member => Registrations.Contains(member.Name)))
        {
            return [];
        }

        return program.Zip(context.Modules)
            .SelectMany(each => FindingsOf(each.First, program), (each, finding) => finding with { Document = each.Second.Document });
    }

    private static IEnumerable<AnalyzerFinding> FindingsOf(RDWebProgramModule module, ImmutableArray<RDWebProgramModule> program)
    {
        var branches = ConditionalCompilationBlocks.Of(module.Parse.PrecompilerTrivia);
        foreach (var procedure in module.SyntaxTree!.Children.OfType<MemberDeclarationNode>())
        {
            foreach (var statement in procedure.Descendants().OfType<CallStatementNode>())
            {
                if (statement.GetCall() is not (MemberAccessExpressionNode { Member.IdentifierName: var method } callee, { Length: 2 } arguments)
                    || !Registrations.Contains(method)
                    || IndexExpressionNode.ArgumentFor(arguments, 0, "Name") is not { } name
                    || IndexExpressionNode.ArgumentFor(arguments, 1, "Factory") is not { } factory
                    || callee.Owner is SimpleNameExpressionNode { IdentifierName: var receiver } && IsSomethingElse(procedure, receiver)
                    || branches.IsConditional(statement.SourceLocation))
                {
                    continue;
                }

                foreach (var finding in FindingsOf(name, factory, Is(method, Singleton), module, program))
                {
                    yield return finding;
                }
            }
        }
    }

    // the findings of one registration, whose arguments are the service and what makes it.
    private static IEnumerable<AnalyzerFinding> FindingsOf(ExpressionNode name, ExpressionNode factory, bool isSingleton, RDWebProgramModule module,
        ImmutableArray<RDWebProgramModule> program)
    {
        var service = TextOf(name) is { } text ? RDWebServiceNames.LastPartOf(text) : null;
        if (ClassNamedBy(name, module, program) is { } type)
        {
            service = type.Name;
            yield return Finding(name, AnalyzerMessages.Format(RDWebResources.ServiceRegistration_NotText, type.Name));
        }

        if (TextOf(factory) is { } made && RDWebServiceNames.IsOfFunction(made))
        {
            if (RDWebServiceNames.FunctionOf(program, made) is not { } found)
            {
                yield return Finding(factory, AnalyzerMessages.Format(RDWebResources.ServiceRegistration_NoFunction, made));
            }
            else if (service is not null && RDWebServiceNames.ReturnedClassOf(program, found.Module, found.Function) is { } returned
                && RDWebServiceNames.FitOf(program, returned, service) is RDWebServiceFit.DoesNotFit)
            {
                yield return Finding(factory,
                    AnalyzerMessages.Format(RDWebResources.ServiceRegistration_FunctionNotItsType, made, returned.Name, service));
            }

            yield break;
        }

        // only a singleton takes a new object: for the other two it is error 5, whatever its class.
        var named = TextOf(factory);
        var written = named ?? (isSingleton && factory is NewExpressionNode { TypeExpression: SimpleNameExpressionNode of } ? of.IdentifierName : null);
        if ((written is null ? ClassNamedBy(factory, module, program) : RDWebServiceNames.ClassOf(program, written)) is { } provider)
        {
            if (service is not null && !RDWebServiceNames.IsOfType(provider.SyntaxTree!, provider.Name, service))
            {
                yield return Finding(factory, AnalyzerMessages.Format(RDWebResources.ServiceRegistration_ClassNotItsType, provider.Name, service));
            }
            else if (isSingleton && named is null && provider.SyntaxTree!.IsStateful())
            {
                yield return Finding(factory, AnalyzerMessages.Format(RDWebResources.ServiceRegistration_InstanceState, provider.Name));
            }
            else if (named is not null && RDWebServiceNames.HasCreateWithoutInstance(provider))
            {
                yield return Finding(factory, AnalyzerMessages.Format(RDWebResources.ServiceRegistration_CreateWithoutInstance, provider.Name));
            }
        }
        else if (named is not null)
        {
            // it may be a function written without its module.
            var message = AnalyzerMessages.Format(RDWebResources.ServiceRegistration_NoClass, named);
            yield return Finding(factory, FunctionsNamed(named, program).Take(2).ToArray() is [var function]
                ? $"{message} {AnalyzerMessages.Format(RDWebResources.ServiceRegistration_FunctionWithModule, function)}"
                : message);
        }
    }

    private static AnalyzerFinding Finding(ExpressionNode at, string message)
        => new(RDWebDiagnostics.UnmakeableServiceRegistration, at.SourceLocation.Range, DiagnosticSeverity.Warning, message);

    private static bool Is(string name, string expected) => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);

    // the text an argument is, when it is one string literal.
    private static string? TextOf(ExpressionNode? argument)
        => argument is LiteralExpressionNode { StaticValue: VBStringValue { Value: { Length: > 0 } text } } ? text : null;

    // whether a procedure declares a name as a variable or a parameter of a type that is no ServiceCollection.
    private static bool IsSomethingElse(MemberDeclarationNode procedure, string name)
        => procedure.WrittenDescendants().Any(declared => declared is VariableDeclarationNode or ParameterDeclarationNode && IsNamed(declared, name)
            && declared.Children.OfType<AsTypeExpressionNode>().Any(type => !Is(type.TypeName, CollectionClass)));

    // the class of the program an expression names, its default instance: a class's name that nothing else has, in the module of the call or as a member of
    // a standard module.
    private static RDWebProgramModule? ClassNamedBy(ExpressionNode? written, RDWebProgramModule module, ImmutableArray<RDWebProgramModule> program)
        => written is SimpleNameExpressionNode { TypeHint: null, IdentifierName: var name }
            && RDWebServiceNames.ClassOf(program, name) is { } named
            && !module.SyntaxTree!.WrittenDescendants().Any(declared => IsNamed(declared, name))
            && !program.Where(other => !other.IsClass).SelectMany(other => MembersOf(other.SyntaxTree!)).Any(declared => IsNamed(declared, name))
                ? named
                : null;

    // what a module declares at its own level, the constants of its enumerations included.
    private static IEnumerable<SyntaxNode> MembersOf(ModuleNode module)
        => module.Children.Concat(module.Children.OfType<MemberDeclarationNode>().Where(member => member.MemberKind is MemberKind.Enum)
            .SelectMany(member => member.Children));

    // each public function of a standard module that has the name, as Module.Function.
    private static IEnumerable<string> FunctionsNamed(string name, ImmutableArray<RDWebProgramModule> program)
        => from module in program
           where !module.IsClass
           let function = module.PublicFunction(name)
           where function is not null
           select $"{module.Name}.{function.Name}";

    private static bool IsNamed(SyntaxNode node, string name)
        => node switch
        {
            VariableDeclarationNode variable => Is(variable.Name, name),
            ParameterDeclarationNode parameter => Is(parameter.Name, name),
            ConstantDeclarationNode constant => Is(constant.Name, name),
            MemberDeclarationNode member => Is(member.Name, name),
            _ => false,
        };
}
