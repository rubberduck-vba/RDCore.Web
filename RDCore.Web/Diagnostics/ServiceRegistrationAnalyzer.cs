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
                    yield return Finding(factory!, WithClosest(AnalyzerMessages.Format(RDWebResources.ServiceRegistration_NoFunction, made),
                        ClosestOf(made, program.Functions)));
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
            // a function written without its module is the closest name there is.
            var functions = program.Functions.Where(each => Is(RDWebServiceNames.LastPartOf(each), named)).ToArray();
            yield return Finding(factory!, WithClosest(AnalyzerMessages.Format(RDWebResources.ServiceRegistration_NoClass, named),
                functions.Length == 0 ? ClosestOf(named, program.Classes) : functions.Length == 1 ? functions[0] : null));
        }
    }

    private static AnalyzerFinding Finding(ExpressionNode at, string message)
        => new(RDWebDiagnostics.UnmakeableServiceRegistration, at.SourceLocation.Range, DiagnosticSeverity.Warning, message);

    private static string WithClosest(string message, string? closest)
        => closest is null ? message : $"{message} {AnalyzerMessages.Format(RDWebResources.ServiceRegistration_Closest, closest)}";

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

    // the name that differs the least from what is written, by a quarter of its characters at most; none when two are as close.
    private static string? ClosestOf(string written, IEnumerable<string> names)
    {
        var close = names.Select(name => (Name: name, Edits: EditsBetween(written.ToUpperInvariant(), name.ToUpperInvariant())))
            .Where(each => each.Edits <= Math.Max(1, written.Length / 4))
            .OrderBy(each => each.Edits)
            .Take(2)
            .ToArray();
        return close is [var only] ? only.Name : close is [var first, var second] && first.Edits < second.Edits ? first.Name : null;
    }

    // how many characters are added, removed or replaced to write one name as the other (the Levenshtein distance).
    private static int EditsBetween(string one, string other)
    {
        var edits = Enumerable.Range(0, other.Length + 1).ToArray();
        for (var row = 1; row <= one.Length; row++)
        {
            var diagonal = edits[0];
            edits[0] = row;
            for (var column = 1; column <= other.Length; column++)
            {
                var replaced = diagonal + (one[row - 1] == other[column - 1] ? 0 : 1);
                diagonal = edits[column];
                edits[column] = Math.Min(replaced, Math.Min(edits[column], edits[column - 1]) + 1);
            }
        }

        return edits[^1];
    }

    // the modules of the program, and the names a registration may give: its classes', and each public function of a standard module, as Module.Function.
    private sealed class ProgramNames(ImmutableArray<RDWebProgramModule> modules, bool hasProjectReferences)
    {
        private readonly HashSet<string> _moduleNames = modules.Select(module => module.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        public ImmutableArray<RDWebProgramModule> Modules { get; } = modules;

        // whether a name the program does not have may be one of another project's.
        public bool HasProjectReferences { get; } = hasProjectReferences;

        public IEnumerable<string> Classes => Modules.Where(module => module.IsClass).Select(module => module.Name);

        public IEnumerable<string> Functions
            => from module in Modules
               where !module.IsClass
               from member in module.SyntaxTree!.Children.OfType<MemberDeclarationNode>()
               where module.PublicFunction(member.Name) == member
               select $"{module.Name}.{member.Name}";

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
