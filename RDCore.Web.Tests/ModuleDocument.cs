using RDCore.SDK.Model;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Abstract;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.AST.Directives;
using RDCore.SDK.Model.AST.Expressions;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.SDK.Workspace;

namespace RDCore.Web.Tests;

// the document of one module, its parse built as the parser builds it, one line at a time in the order the test writes them: attributes, module
// annotations and Implements first, then each member, its annotations on the lines immediately above it, and each of its parameters with its As clause
// (none for a type of null), Optional, ParamArray, array bounds, type hint and fixed length as it says.
internal sealed class ModuleDocument(string file)
{
    private static int _next;

    private readonly Uri _file = new($"file:///c:/app/{file}");
    private readonly List<SyntaxNode> _children = [];
    private readonly List<SyntaxNode> _trivia = [];
    private int _line;

    public sealed record Parameter(string Name, string? Type, string? Qualifier = null)
    {
        public bool IsOptional { get; init; }

        public bool IsParamArray { get; init; }

        public bool IsArray { get; init; }

        public string? TypeHint { get; init; }

        public string? FixedLength { get; init; }
    }

    // a class module (.cls), its file header first, or a standard module (.bas).
    public static ModuleDocument Class(string name) => new ModuleDocument($"{name}.cls").Header("VERSION 1.0 CLASS");

    public static ModuleDocument Standard(string name) => new($"{name}.bas");

    private ModuleDocument Header(string source)
    {
        _trivia.Add(new ModuleHeaderTriviaNode(Id(), Line(_line), source));
        _line++;
        return this;
    }

    public ModuleDocument Predeclared()
    {
        _children.Add(new AttributeDirectiveNode(Id(), Line(_line), "VB_PredeclaredId", "True", null));
        _line++;
        return this;
    }

    public ModuleDocument Annotation(string name, params string[] arguments)
    {
        _trivia.AddRange(Annotated(_line++, name, arguments));
        return this;
    }

    // an annotation whose argument is a name, not a string literal: '@Authorize Admins. Written right above a member, it is the member's.
    public ModuleDocument AnnotationWithName(string name, string argument)
    {
        var line = _line++;
        return Written(line, $"'@{name} {argument}",
            new AnnotationTriviaNode(Id(), Line(line), name, [new SimpleNameExpressionNode(Id(), Line(line), argument)]));
    }

    // an annotation whose argument is a number: '@KeptMachine 42. Written right above a member, it is the member's.
    public ModuleDocument AnnotationWithNumber(string name, int argument)
    {
        var line = _line++;
        return Written(line, $"'@{name} {argument}",
            new AnnotationTriviaNode(Id(), Line(line), name, [new LiteralExpressionNode(Id(), Line(line), new VBLongValue(argument))]));
    }

    private ModuleDocument Written(int line, string comment, AnnotationTriviaNode annotation)
    {
        _trivia.AddRange([new CommentTriviaNode(Id(), Line(line), comment), annotation]);
        return this;
    }

    // a blank line: the annotations above it are the module's, and none of the member's after it.
    public ModuleDocument Blank()
    {
        _line++;
        return this;
    }

    public ModuleDocument Implements(string name)
    {
        _children.Add(new ImplementsDirectiveNode(Id(), Line(_line), new SimpleNameExpressionNode(Id(), Line(_line), name)));
        _line++;
        return this;
    }

    // a variable of the module: Private name, or Private WithEvents name.
    public ModuleDocument Variable(string name, bool isWithEvents = false)
    {
        _children.Add(new VariableDeclarationNode(Id(), Line(_line), name, [], AccessModifier.Private, IsWithEvents: isWithEvents));
        _line++;
        return this;
    }

    // a type of the module: a MemberKind.Enum, or a MemberKind.UserDefinedType.
    public ModuleDocument DeclaredType(string name, MemberKind kind)
    {
        _children.Add(new MemberDeclarationNode(Id(), Line(_line, 0, _line + 2), [], name, kind, AccessModifier.Public));
        _line += 3;
        return this;
    }

    // a Sub that declares a local variable, with Dim or with Static, or a Static Sub, whose Dim is one.
    public ModuleDocument SubWithLocal(string name, string local, bool isStaticLocal = false, bool isStaticSub = false)
    {
        var line = _line;
        _children.Add(new MemberDeclarationNode(Id(), Line(line, 0, line + 2), [new VariableDeclarationNode(Id(), Line(line + 1), local, [],
            IsStatic: isStaticLocal)], name, MemberKind.Procedure, AccessModifier.Public, IsStatic: isStaticSub));
        _line += 3;
        return this;
    }

    public ModuleDocument Function(string name, params Parameter[] parameters) => Member(name, MemberKind.Function, [], parameters);

    public ModuleDocument Sub(string name, params Parameter[] parameters) => Member(name, MemberKind.Procedure, [], parameters);

    // a member with its annotations, each a name and its arguments, on the lines above it.
    public ModuleDocument Member(string name, MemberKind kind, (string Name, string[] Arguments)[] annotations, params Parameter[] parameters)
        => Declare(name, kind, annotations, parameters, returns: null);

    // a Function with its As clause after its parameters: the Name of returns is unused.
    public ModuleDocument FunctionAs(string name, Parameter returns, (string Name, string[] Arguments)[] annotations, params Parameter[] parameters)
        => Declare(name, MemberKind.Function, annotations, parameters, returns);

    // a Private Function with its As clause, as FunctionAs declares a public one.
    public ModuleDocument PrivateFunctionAs(string name, Parameter returns, params Parameter[] parameters)
        => Declare(name, MemberKind.Function, [], parameters, returns, AccessModifier.Private);

    private ModuleDocument Declare(string name, MemberKind kind, (string Name, string[] Arguments)[] annotations, Parameter[] parameters, Parameter? returns,
        AccessModifier access = AccessModifier.Public)
    {
        foreach (var (annotation, arguments) in annotations)
        {
            _trivia.AddRange(Annotated(_line++, annotation, arguments));
        }

        var line = _line;
        List<SyntaxNode> declared = [.. parameters.Select((parameter, index) => new ParameterDeclarationNode(Id(), Line(line, 30 + 20 * index),
            parameter.Name, ParameterKind.ExplicitByVal, parameter.IsOptional, parameter.IsParamArray,
            Children: parameter.Type is null ? [] : [new AsTypeExpressionNode(Id(), Line(line, 40 + 20 * index), parameter.Type, parameter.Qualifier,
                FixedLength: parameter.FixedLength)],
            IsArray: parameter.IsArray, TypeHint: parameter.TypeHint))];
        if (returns?.Type is { } type)
        {
            declared.Add(new AsTypeExpressionNode(Id(), Line(line, 50 + 20 * parameters.Length), type, returns.Qualifier));
        }

        _children.Add(new MemberDeclarationNode(Id(), Line(line, 0, line + 1), [.. declared], name, kind, access));
        _line += 2;
        return this;
    }

    public RDCoreDocument Build()
        => new(_file, new ModuleParseResult { SyntaxTree = new ModuleNode(Id(), Line(0, 0, _line), [.. _children]), Trivia = [.. _trivia] });

    private SyntaxNodeId Id() => new(_file.ToString(), [Interlocked.Increment(ref _next)]);

    private SourceLocation Line(int line, int start = 0, int? last = null)
        => new() { Uri = _file, Range = new SourceRange(line, start, last ?? line, 60) };

    private SyntaxNode[] Annotated(int line, string name, string[] arguments)
        => [new CommentTriviaNode(Id(), Line(line), $"'@{name}"),
            new AnnotationTriviaNode(Id(), Line(line), name,
                [.. arguments.Select(argument => new LiteralExpressionNode(Id(), Line(line), new VBStringValue(argument)))])];
}
