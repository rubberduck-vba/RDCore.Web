using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.AST.Statements;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.SDK.Semantics;
using RDCore.Web.Endpoints;
using RDCore.Web.Hosting;
using RDCore.Web.Services;
using System.Collections.Immutable;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// <c>RDW00011</c> (<see cref="RDWebDiagnostics.UnmakeableServiceRegistration"/>): a call of <c>AddScoped</c>, <c>AddTransient</c> or <c>AddSingleton</c>
/// that provides no service: it names a class or a function that the program does not have, or one that does not give the service, it does not name the
/// service with text, or it gives <c>AddSingleton</c> an object of a class with variables of its own.
/// </summary>
/// <remarks>
/// <para>
/// The call is one on a variable or a parameter declared <c>As RDWeb.ServiceCollection</c>, on the <c>Services</c> of one declared
/// <c>As RDWeb.WebApplicationBuilder</c>, or on either through a <c>With</c> block. It is reported as a warning at the argument that is wrong.
/// </para>
/// <para>
/// What the declarations of the program do not settle is not reported: a name that is not one string literal, a function that returns <c>Object</c>,
/// <c>Variant</c> or a type the program does not declare, a call in a branch of an <c>#If</c> block, a project with a module that has a syntax error, and a
/// name the program does not have when its project references another project.
/// </para>
/// </remarks>
public sealed class ServiceRegistrationAnalyzer : IProjectModulesAnalyzer
{
    // the library's classes a registration is made on: ServiceCollection, and WebApplicationBuilder, whose Services is one.
    private const string CollectionClass = "ServiceCollection";
    private const string BuilderClass = "WebApplicationBuilder";
    private const string CollectionProperty = "Services";

    private const string Singleton = "AddSingleton";

    private static readonly HashSet<string> Registrations = new(StringComparer.OrdinalIgnoreCase) { "AddScoped", "AddTransient", Singleton };

    /// <inheritdoc/>
    public IReadOnlyList<RDCoreDiagnosticCode> Codes => [RDWebDiagnostics.UnmakeableServiceRegistration];

    /// <inheritdoc/>
    public IEnumerable<AnalyzerFinding> Analyze(ProjectModulesAnalysisContext context)
    {
        if (context.Modules.Any(module => !module.ParseResult.IsSuccess))
        {
            return [];
        }

        var program = new ProgramNames([.. context.Modules.Select(module => new RDWebProgramModule(module.ModuleName, module.ModuleKind, module.ParseResult))],
            context.Project.ProjectReferences.Any());
        return program.Modules.Zip(context.Modules)
            .SelectMany(each => FindingsOf(each.First, program), (each, finding) => finding with { Document = each.Second.Document });
    }

    private static IEnumerable<AnalyzerFinding> FindingsOf(RDWebProgramModule module, ProgramNames program)
    {
        var tree = module.SyntaxTree!;
        var calls = tree.Descendants().OfType<CallStatementNode>().Select(call => (Statement: call, Written: CallOf(call)))
            .Where(call => call.Written.Callee is MemberAccessExpressionNode { Member.IdentifierName: var name } && Registrations.Contains(name))
            .ToArray();
        if (calls.Length == 0)
        {
            yield break;
        }

        var parents = tree.WrittenParents();
        var branches = ConditionalCompilationBlocks.Of(module.Parse.PrecompilerTrivia);
        foreach (var (statement, (callee, arguments)) in calls)
        {
            var scope = new Scope(program, tree, parents, statement);
            var method = (MemberAccessExpressionNode)callee;
            if (branches.IsConditional(statement.SourceLocation) || scope.LibraryClassOf(method.Owner, statement) != CollectionClass)
            {
                continue;
            }

            foreach (var finding in FindingsOf(ArgumentOf(arguments, 0, "Name"), ArgumentOf(arguments, 1, "Factory"),
                Is(method.Member.IdentifierName, Singleton), scope, program))
            {
                yield return finding;
            }
        }
    }

    // the findings of one registration, whose arguments are the service and what makes it.
    private static IEnumerable<AnalyzerFinding> FindingsOf(ExpressionNode? name, ExpressionNode? factory, bool isSingleton, Scope scope, ProgramNames program)
    {
        var service = TextOf(name) is { } text ? RDWebServiceNames.LastPartOf(text) : null;
        if (scope.ClassNamedBy(name) is { } type)
        {
            service = type.Name;
            yield return Finding(name!, AnalyzerMessages.Format(RDWebResources.ServiceRegistration_NotText, type.Name));
        }

        if (TextOf(factory) is { } made && RDWebServiceNames.IsOfFunction(made))
        {
            if (RDWebServiceNames.FunctionOf(program.Modules, made) is not { } found)
            {
                if (!program.HasProjectReferences)
                {
                    yield return Finding(factory!, AnalyzerMessages.Format(RDWebResources.ServiceRegistration_NoFunction, made));
                }
            }
            else if (service is not null && RDWebServiceNames.ReturnedClassOf(program.Modules, found.Module, found.Function) is { } returned
                && RDWebServiceNames.FitOf(program.Modules, returned, service) is RDWebServiceFit.DoesNotFit)
            {
                yield return Finding(factory!,
                    AnalyzerMessages.Format(RDWebResources.ServiceRegistration_FunctionNotItsType, made, returned.Name, service));
            }

            yield break;
        }

        // only a singleton takes a new object: for the other two it is error 5, whatever its class.
        var named = TextOf(factory);
        var written = named ?? (isSingleton && factory is NewExpressionNode { TypeExpression: SimpleNameExpressionNode of } ? of.IdentifierName : null);
        if ((written is null ? scope.ClassNamedBy(factory) : RDWebServiceNames.ClassOf(program.Modules, written)) is { } provider)
        {
            if (service is not null && !RDWebServiceNames.IsOfType(provider.SyntaxTree!, provider.Name, service))
            {
                yield return Finding(factory!, AnalyzerMessages.Format(RDWebResources.ServiceRegistration_ClassNotItsType, provider.Name, service));
            }
            else if (isSingleton && named is null && RDWebServiceNames.HoldsState(provider.SyntaxTree!))
            {
                yield return Finding(factory!, AnalyzerMessages.Format(RDWebResources.ServiceRegistration_InstanceState, provider.Name));
            }
        }
        else if (named is not null && !program.HasProjectReferences)
        {
            // it may be a function written without its module.
            var message = AnalyzerMessages.Format(RDWebResources.ServiceRegistration_NoClass, named);
            yield return Finding(factory!, program.FunctionsNamed(named).Take(2).ToArray() is [var function]
                ? $"{message} {AnalyzerMessages.Format(RDWebResources.ServiceRegistration_FunctionWithModule, function)}"
                : message);
        }
    }

    private static AnalyzerFinding Finding(ExpressionNode at, string message)
        => new(RDWebDiagnostics.UnmakeableServiceRegistration, at.SourceLocation.Range, DiagnosticSeverity.Warning, message);

    private static bool Is(string name, string expected) => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);

    // what a call statement calls, and its arguments: with Call, they are written in the parentheses after the name (MS-VBAL §5.4.2.1).
    private static (ExpressionNode Callee, ImmutableArray<ExpressionNode> Arguments) CallOf(CallStatementNode call)
        => call is { Callee: IndexExpressionNode index, Arguments.IsEmpty: true } ? (index.Callee, index.Arguments) : (call.Callee, call.Arguments);

    // the argument of a parameter: the one that names it, or the one at its position.
    private static ExpressionNode? ArgumentOf(ImmutableArray<ExpressionNode> arguments, int position, string parameter)
    {
        var argument = arguments.OfType<NamedArgumentNode>().FirstOrDefault(named => Is(named.Name, parameter))?.Value
            ?? (arguments.ElementAtOrDefault(position) is { } positional and not NamedArgumentNode ? positional : null);
        return argument is ByValArgumentExpressionNode byVal ? byVal.Operand : argument;
    }

    // the text an argument is, when it is one string literal.
    private static string? TextOf(ExpressionNode? argument)
        => argument is LiteralExpressionNode { StaticValue: VBStringValue { Value: { Length: > 0 } text } } ? text : null;

    // the modules of the program, and what a call may name in them.
    private sealed class ProgramNames(ImmutableArray<RDWebProgramModule> modules, bool hasProjectReferences)
    {
        private readonly HashSet<string> _moduleNames = modules.Select(module => module.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        public ImmutableArray<RDWebProgramModule> Modules { get; } = modules;

        // whether a name the program does not have may be one of another project's.
        public bool HasProjectReferences { get; } = hasProjectReferences;

        // each public function of a standard module that has the name, as Module.Function.
        public IEnumerable<string> FunctionsNamed(string name)
            => from module in Modules
               where !module.IsClass
               let function = module.PublicFunction(name)
               where function is not null
               select $"{module.Name}.{function.Name}";

        public bool HasModule(string name) => _moduleNames.Contains(name);
    }

    // the names a call may use where it is written: those of its procedure, then its module's, then those of the other standard modules.
    private sealed class Scope(ProgramNames program, ModuleNode module, IReadOnlyDictionary<SyntaxNode, SyntaxNode> parents, CallStatementNode call)
    {
        // the class of the RDWeb library an expression is declared as, ServiceCollection or WebApplicationBuilder; none for any other expression. One with
        // no owner is a member of the With block around the statement (MS-VBAL §5.4.2.21).
        public string? LibraryClassOf(ExpressionNode? written, SyntaxNode statement)
            => written switch
            {
                null => WithAround(statement) is { } with ? LibraryClassOf(with.WithExpression, with) : null,
                SimpleNameExpressionNode name => DeclaredClassOf(name.IdentifierName),
                MemberAccessExpressionNode { Member.IdentifierName: var member, Owner: var owner } when Is(member, CollectionProperty)
                    && LibraryClassOf(owner, statement) == BuilderClass => CollectionClass,
                _ => null,
            };

        // the class of the program an expression names, its default instance: a class's name that nothing else the call sees has.
        public RDWebProgramModule? ClassNamedBy(ExpressionNode? written)
            => written is SimpleNameExpressionNode { TypeHint: null, IdentifierName: var name }
                && RDWebServiceNames.ClassOf(program.Modules, name) is { } named
                && DeclarationsOf(name).Length == 0
                && !program.Modules.Any(other => !other.IsClass && DeclaredIn(other.SyntaxTree!, name).Any())
                    ? named
                    : null;

        private WithStatementNode? WithAround(SyntaxNode statement)
        {
            // the expression of a With is outside its block: a statement is never in one, and a With is asked for the one around it.
            var node = parents.GetValueOrDefault(statement);
            while (node is not (null or WithStatementNode))
            {
                node = parents.GetValueOrDefault(node);
            }

            return node as WithStatementNode;
        }

        private string? DeclaredClassOf(string name)
        {
            var declared = DeclarationsOf(name) is [VariableDeclarationNode or ParameterDeclarationNode] only
                ? only[0].Children.OfType<AsTypeExpressionNode>().FirstOrDefault()
                : null;
            return declared is null ? null
                : RDWebParameters.IsLibraryClass(declared, CollectionClass, program.HasModule) ? CollectionClass
                : RDWebParameters.IsLibraryClass(declared, BuilderClass, program.HasModule) ? BuilderClass
                : null;
        }

        // the declarations of a name in the call's procedure, or, when it has none, in its module.
        private SyntaxNode[] DeclarationsOf(string name)
        {
            SyntaxNode node = call;
            while (node is not MemberDeclarationNode && parents.TryGetValue(node, out var parent))
            {
                node = parent;
            }

            var own = node.WrittenDescendants().Where(declared => IsNamed(declared, name)).ToArray();
            return own.Length > 0 ? own : [.. DeclaredIn(module, name)];
        }

        // the declarations of a name in a module's own scope, the constants of its enumerations included.
        private static IEnumerable<SyntaxNode> DeclaredIn(ModuleNode module, string name)
            => module.Children.Concat(module.Children.OfType<MemberDeclarationNode>().Where(member => member.MemberKind is MemberKind.Enum)
                .SelectMany(member => member.Children)).Where(declared => IsNamed(declared, name));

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
}
