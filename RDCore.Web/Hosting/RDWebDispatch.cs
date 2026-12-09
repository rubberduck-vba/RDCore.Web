using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Services;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;

namespace RDCore.Web.Hosting;

// a request to one endpoint as one run on one machine: the request's context, the services its factory and filters take, the filters, the controller's
// factory, its hooks, the action, and the library's reading of the action's value. Only the request's own values change from one request to the next.
internal sealed class RDWebDispatch(ProgramInvocation template, ImmutableArray<ProgramCall> calls)
{
    // the call whose value is the request's RDWeb.RequestContext, which every other call, the factory, the hooks and the action are given by this name.
    public const string RequestCall = "request";

    public const string RequestsModule = "RDWeb.Requests";

    // the request's run: its context made from the request first, then the template's calls, with the procedure's arguments the request bound. The
    // library reads the request from its JSON text.
    public ProgramInvocation InvocationOf(JsonObject request, IReadOnlyDictionary<string, JsonNode?> arguments)
        => template with
        {
            Arguments = arguments,
            Calls = [new ProgramCall(RequestCall, RequestsModule, "ContextOf", [new ProgramValueArgument("request", JsonValue.Create(request.ToJsonString()))]),
                .. calls],
        };

    // the template, for the tests: the calls after the request's.
    internal ProgramInvocation Template => template with { Calls = calls };
}

// plans each endpoint's run once, at startup, from the services there are: those Program.Run registers, and the '@Service classes it does not name.
internal sealed class RDWebDispatchPlanner
{
    // how a service is made: a function (Procedure), on its class's default instance when it is a class's, or New when there is none; its parameters are
    // services too.
    private sealed record class Maker(string Name, RDWebServiceLifetime Lifetime, string Module, string? Procedure,
        ImmutableArray<ParameterDeclarationNode> Parameters);

    private readonly Dictionary<string, Maker> _makers;
    private readonly IReadOnlyList<RDWebProgramModule> _modules;
    private readonly RDWebApplicationConfiguration _configuration;
    private readonly HashSet<string> _moduleNames;

    private RDWebDispatchPlanner(IReadOnlyList<RDWebProgramModule> modules, RDWebApplicationConfiguration configuration, Dictionary<string, Maker> makers)
    {
        _modules = modules;
        _configuration = configuration;
        _makers = makers;
        _moduleNames = modules.Select(module => module.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // whether the program is served with RDWeb's dispatch, which the RDWeb library runs: it has Program.Run, a '@Service class, a controller class with a
    // default instance or that Implements a hook of RDWeb, an action given the request's context, or an action that returns an RDWeb.Result, which only the
    // dispatch answers with its status. Any other program is served as each endpoint's procedure alone.
    public static bool Applies(IReadOnlyList<RDWebProgramModule> modules, IReadOnlyCollection<RDWebService> services, IEnumerable<RDWebEndpoint> endpoints)
    {
        var dispatched = modules.Where(module => module.IsClass && (module.SyntaxTree!.IsPredeclared() || ImplementsAHook(module.SyntaxTree!)))
            .Select(module => module.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return RDWebStartup.HasEntryPoint(modules) || services.Count > 0
            || endpoints.Any(endpoint => dispatched.Contains(endpoint.ModuleName) || endpoint.ContextParameters.Length > 0 || endpoint.ReturnsResult);
    }

    // an Implements statement may qualify the interface with its project's name (RDWeb.IRequestHook): its last part is the interface's own name.
    private static bool ImplementsAHook(ModuleNode module)
        => module.GetImplementedInterfaceNames().Any(written => written[(written.LastIndexOf('.') + 1)..] is var name
            && (string.Equals(name, "IRequestHook", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "IErrorHook", StringComparison.OrdinalIgnoreCase)));

    // the planner of a program's endpoints: services is each '@Service class's (RDWebServiceReader.Distinct), and configuration what Program.Run recorded.
    // A registration of Program.Run wins over a '@Service class of its name.
    public static RDWebDispatchPlanner Create(IReadOnlyList<RDWebProgramModule> modules, RDWebApplicationConfiguration configuration,
        IEnumerable<RDWebService> services)
    {
        // authentication and authorization are not served: a program that asks for them is refused, so that nothing it protects is served to anyone.
        if (configuration.AuthenticationSchemes.Concat(configuration.Policies).FirstOrDefault() is { } asked)
        {
            throw Refused(RDWebResources.Startup_AuthenticationNotServed, asked);
        }

        if (modules.FirstOrDefault(module => HasAnnotation(module, RDWebAnnotations.Authorize, RDWebAnnotations.AllowAnonymous)) is { } annotated)
        {
            throw Refused(RDWebResources.Startup_AuthenticationNotServed, annotated.Name);
        }

        var makers = new Dictionary<string, Maker>(StringComparer.OrdinalIgnoreCase);
        foreach (var service in services)
        {
            var module = ModuleOf(modules, service.ClassName)!;
            makers[service.Name] = service.IsPredeclared
                ? new Maker(service.Name, service.Lifetime, module.Name, RDWebServiceReader.DefaultFactory,
                    FunctionOf(module, RDWebServiceReader.DefaultFactory, service.ClassName).Children.OfType<ParameterDeclarationNode>().ToImmutableArray())
                : new Maker(service.Name, service.Lifetime, module.Name, Procedure: null, []);
        }

        foreach (var registration in configuration.Services)
        {
            var (module, function) = StandardFunctionOf(modules, registration.Factory);
            makers[registration.Name] = new Maker(registration.Name, registration.Lifetime, module.Name, function.Name,
                [.. function.Children.OfType<ParameterDeclarationNode>()]);
        }

        return new RDWebDispatchPlanner(modules, configuration, makers);
    }

    // an endpoint's run: the services first, in the order they are needed, then the filters, the factory of a class with a default instance, the hooks of
    // a class, the action, and RDWeb.Requests.ResponseOf, given the run's value.
    public RDWebDispatch PlanOf(RDWebEndpoint endpoint)
    {
        var plan = new Plan();
        var guards = ImmutableArray.CreateBuilder<ProgramCall>();
        for (var index = 0; index < _configuration.Filters.Length; index++)
        {
            var (module, function) = StandardFunctionOf(_modules, _configuration.Filters[index]);
            guards.Add(new ProgramCall($"filter:{index}", module.Name, function.Name, ArgumentsOf(plan, function, $"{module.Name}.{function.Name}", [])));
        }

        var controller = ModuleOf(_modules, endpoint.ModuleName)!;
        ProgramFactoryCall? factory = null;
        if (controller.IsClass && controller.SyntaxTree!.IsPredeclared())
        {
            var name = controller.Parse.GetModuleAnnotations(RDWebAnnotations.Catalogue).FirstOrDefault(annotation => annotation.IsNamed(RDWebAnnotations.ControllerFactory))
                ?.GetStringArgument() is { Length: > 0 } written ? written : RDWebServiceReader.DefaultFactory;
            var function = FunctionOf(controller, name, controller.Name);
            factory = new ProgramFactoryCall(function.Name, ArgumentsOf(plan, function, $"{controller.Name}.{function.Name}", []));
        }

        var invocation = new ProgramInvocation(endpoint.ModuleName, endpoint.ProcedureName, ImmutableDictionary<string, JsonNode?>.Empty)
        {
            ProcedureArguments = [.. endpoint.ContextParameters.Select(parameter => new ProgramCallArgument(parameter, RDWebDispatch.RequestCall))],
            Guards = guards.ToImmutable(),
            Factory = factory,
            BeforeProcedure = controller.IsClass ? new ProgramHookCall("RDWeb.IRequestHook", "OnRequest", [Request("request")]) : null,
            OnError = controller.IsClass
                ? new ProgramHookCall("RDWeb.IErrorHook", "OnError",
                    [Request("request"), new ProgramErrorArgument("number", ProgramErrorPart.Number),
                        new ProgramErrorArgument("description", ProgramErrorPart.Description)])
                : null,
            ResultCalls = [new ProgramCall("response", RDWebDispatch.RequestsModule, "ResponseOf", [new ProgramResultArgument("value")])],
        };
        return new RDWebDispatch(invocation, plan.Calls.ToImmutable());

        static ProgramCallArgument Request(string parameter) => new(parameter, RDWebDispatch.RequestCall);
    }

    // the calls of one endpoint's run, each named once: a scoped service's by its name, a singleton's by its name, a transient one's by its name and a count.
    private sealed class Plan
    {
        public ImmutableArray<ProgramCall>.Builder Calls { get; } = ImmutableArray.CreateBuilder<ProgramCall>();

        public HashSet<string> Named { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int Transients { get; set; }
    }

    // a function's arguments: each parameter given the service its declared type names. needing is the chain of services being made, which the function is
    // the factory of the last of, for a cycle and for a singleton's.
    private ImmutableArray<ProgramArgument> ArgumentsOf(Plan plan, MemberDeclarationNode function, string owner, ImmutableArray<Maker> needing)
        => [.. function.Children.OfType<ParameterDeclarationNode>()
            .Select(parameter => (ProgramArgument)new ProgramCallArgument(parameter.Name, CallOf(plan, parameter, owner, needing)))];

    // the call whose value a parameter is given, planned when it is not yet.
    private string CallOf(Plan plan, ParameterDeclarationNode parameter, string owner, ImmutableArray<Maker> needing)
    {
        if (RDWebParameters.ObjectTypeOf(parameter) is not { } type)
        {
            throw Refused(RDWebResources.Startup_NonObjectParameter, parameter.Name, owner);
        }

        var singleton = needing.FirstOrDefault(maker => maker.Lifetime is RDWebServiceLifetime.Singleton);
        if (RDWebParameters.IsRequestContext(parameter, _moduleNames.Contains))
        {
            return singleton is null ? RDWebDispatch.RequestCall : throw Refused(RDWebResources.Startup_SingletonTakesShorterLived, singleton.Name,
                RDWebParameters.RequestContext);
        }

        if (!_makers.TryGetValue(type, out var maker))
        {
            throw Refused(RDWebResources.Startup_NoService, type, parameter.Name, owner);
        }

        if (needing.Contains(maker))
        {
            throw Refused(RDWebResources.Startup_ServiceCycle, string.Join(" -> ", needing.Select(each => each.Name).Append(maker.Name)));
        }

        if (singleton is not null && maker.Lifetime is not RDWebServiceLifetime.Singleton)
        {
            throw Refused(RDWebResources.Startup_SingletonTakesShorterLived, singleton.Name, maker.Name);
        }

        var name = maker.Lifetime switch
        {
            RDWebServiceLifetime.Transient => $"transient:{maker.Name}:{plan.Transients++}",
            RDWebServiceLifetime.Singleton => $"singleton:{maker.Name}",
            _ => $"scoped:{maker.Name}",
        };
        if (!plan.Named.Add(name))
        {
            return name;
        }

        var arguments = maker.Procedure is { } procedure
            ? ArgumentsOf(plan, FunctionOf(ModuleOf(_modules, maker.Module)!, procedure, maker.Module), $"{maker.Module}.{procedure}", needing.Add(maker))
            : [];
        plan.Calls.Add(new ProgramCall(name, maker.Module, maker.Procedure, arguments, MachineHeld: maker.Lifetime is RDWebServiceLifetime.Singleton));
        return name;
    }

    private static RDWebProgramModule? ModuleOf(IEnumerable<RDWebProgramModule> modules, string name)
        => modules.FirstOrDefault(module => string.Equals(module.Name, name, StringComparison.OrdinalIgnoreCase));

    // a public function of a module, which a factory names: a startup error when the module has none of that name.
    private static MemberDeclarationNode FunctionOf(RDWebProgramModule module, string name, string owner)
        => module.PublicFunction(name) ?? throw Refused(RDWebResources.Startup_NoFunction, $"{module.Name}.{name}", owner);

    // the public function of a standard module that a registration or a filter names as Module.Function.
    private static (RDWebProgramModule Module, MemberDeclarationNode Function) StandardFunctionOf(IEnumerable<RDWebProgramModule> modules, string named)
    {
        var dot = named.LastIndexOf('.');
        if (dot <= 0 || ModuleOf(modules, named[..dot]) is not { IsClass: false } module || module.PublicFunction(named[(dot + 1)..]) is not { } function)
        {
            throw Refused(RDWebResources.Startup_NoFunction, named, $"{RDWebStartup.ProgramModule}.{RDWebStartup.RunProcedure}");
        }

        return (module, function);
    }

    // whether a controller module, or one of its procedures, has one of the annotations.
    private static bool HasAnnotation(RDWebProgramModule module, params string[] names)
        => module.Parse.GetModuleAnnotations(RDWebAnnotations.Catalogue)
            .Concat(module.SyntaxTree!.Children.OfType<MemberDeclarationNode>()
                .SelectMany(member => module.Parse.GetAnnotations(member, RDWebAnnotations.Catalogue)))
            .Any(annotation => names.Any(annotation.IsNamed));

    private static RDWebStartupException Refused(string format, params object[] arguments)
        => new(string.Format(CultureInfo.CurrentUICulture, format, arguments));
}
