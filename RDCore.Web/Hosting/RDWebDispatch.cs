using Microsoft.AspNetCore.Authorization;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.Types;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Services;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;

namespace RDCore.Web.Hosting;

// the function that answers a run-time error no controller answered, and its own names of the three parameters it is given.
internal sealed record class RDWebExceptionHandler(string Module, string Function, string Request, string Number, string Description);

// a request to one endpoint as one run on one machine: the request's context, the services its factory and filters take, the filters, the controller's
// factory, its hooks, the action, and the library's reading of the action's value. Only the request's own values change from one request to the next.
// claims is the claim types RD-VBA reads of a user, by the name of the scheme that signed the user in. exceptionHandler is the program's, the same for
// every endpoint.
internal sealed class RDWebDispatch(ProgramInvocation template, ImmutableArray<ProgramCall> calls,
    IReadOnlyDictionary<string, FrozenSet<string>> claims, RDWebExceptionHandler? exceptionHandler)
{
    public IReadOnlyDictionary<string, FrozenSet<string>> Claims { get; } = claims;

    public RDWebExceptionHandler? ExceptionHandler { get; } = exceptionHandler;

    // the call whose value is the request's RDWeb.RequestContext, which every other call, the factory, the hooks and the action are given by this name.
    public const string RequestCall = "request";

    // the call whose value is the host's RDWeb.Configuration. Only a run that something asks it of has the call. It is given no argument, so that no
    // invocation, and nothing that quotes a call's arguments, has a setting's value: the library's factory holds them.
    public const string ConfigurationCall = "configuration";

    public const string ConfigurationFunction = "HostConfiguration";

    public const string RequestsModule = "RDWeb.Requests";

    // the request's run: its context made from the request first, then the template's calls, with the procedure's arguments the request bound. The
    // library reads the request from its JSON text.
    public ProgramInvocation InvocationOf(JsonObject request, IReadOnlyDictionary<string, JsonNode?> arguments)
        => template with
        {
            Arguments = arguments,
            Calls = [ContextOf(request), .. calls],
        };

    // the exception handler's run, one of its own: the request's context, the function given it, the error's number and its description, and the reading of
    // the function's value. No filter, service, factory or hook.
    public ProgramInvocation InvocationOf(RDWebExceptionHandler handler, JsonObject request, ProgramInvocationResult error)
        => new(handler.Module, handler.Function, ImmutableDictionary<string, JsonNode?>.Empty)
        {
            Calls = [ContextOf(request)],
            ProcedureArguments =
            [
                new ProgramCallArgument(handler.Request, RequestCall),
                new ProgramValueArgument(handler.Number, JsonValue.Create(error.ErrorNumber)),
                new ProgramValueArgument(handler.Description, JsonValue.Create(error.ErrorMessage)),
            ],
            ResultCalls = [ResponseOf()],
        };

    private static ProgramCall ContextOf(JsonObject request)
        => new(RequestCall, RequestsModule, "ContextOf", [new ProgramValueArgument("request", JsonValue.Create(request.ToJsonString()))]);

    // the library's reading of a run's value, the action's or the exception handler's.
    internal static ProgramCall ResponseOf() => new("response", RequestsModule, "ResponseOf", [new ProgramResultArgument("value")]);

    // the template, for the tests: the calls after the request's.
    internal ProgramInvocation Template => template with { Calls = calls };
}

// plans each endpoint's run once, at startup, from the services there are: those Program.Run registers, and the '@Service classes it does not name.
internal sealed class RDWebDispatchPlanner
{
    // how a service is made: a function (Procedure), on its class's default instance when it is a class's, or New when there is none; its parameters are
    // services too.
    private sealed record class Maker(string Name, RDWebServiceLifetime Lifetime, string Module, string? Procedure);

    private readonly Dictionary<string, Maker> _makers;
    private readonly IReadOnlyList<RDWebProgramModule> _modules;
    private readonly RDWebApplicationConfiguration _configuration;
    private readonly HashSet<string> _moduleNames;
    private readonly Dictionary<string, AuthorizationPolicy> _policies;
    private readonly string? _defaultScheme;
    private readonly FrozenDictionary<string, FrozenSet<string>> _claims;
    private RDWebExceptionHandler? _exceptionHandler;

    // the policies of Program.Run by name, which the host adds to the application's authorization options.
    public IReadOnlyDictionary<string, AuthorizationPolicy> Policies => _policies;

    private RDWebDispatchPlanner(IReadOnlyList<RDWebProgramModule> modules, RDWebApplicationConfiguration configuration, Dictionary<string, Maker> makers,
        Dictionary<string, AuthorizationPolicy> policies, string? defaultScheme, FrozenDictionary<string, FrozenSet<string>> claims)
    {
        _policies = policies;
        _defaultScheme = defaultScheme;
        _claims = claims;
        _modules = modules;
        _configuration = configuration;
        _makers = makers;
        _moduleNames = modules.Select(module => module.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // whether the program is served with RDWeb's dispatch, which the RDWeb library runs: it has Program.Run, a '@Service class, a controller class with a
    // default instance or that Implements a hook of RDWeb, an action given the request's context or the host's configuration, or an action that returns
    // an RDWeb.Result, which only the dispatch answers with its status, or an endpoint with '@Authorize or
    // '@AllowAnonymous, whose policies are checked here and whose request says who its user is. Any other program is served as each endpoint's procedure
    // alone.
    public static bool Applies(IReadOnlyList<RDWebProgramModule> modules, IReadOnlyCollection<RDWebService> services, IEnumerable<RDWebEndpoint> endpoints)
    {
        var dispatched = modules.Where(module => module.IsClass && (module.SyntaxTree!.IsPredeclared() || ImplementsAHook(module.SyntaxTree!)))
            .Select(module => module.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return RDWebStartup.HasEntryPoint(modules) || services.Count > 0
            || endpoints.Any(endpoint => dispatched.Contains(endpoint.ModuleName) || endpoint.ContextParameters.Length > 0 || endpoint.ReturnsResult
                || endpoint.AuthorizePolicies.Length > 0 || endpoint.AllowsAnonymous);
    }

    // an Implements statement may qualify the interface with its project's name (RDWeb.IRequestHook): its last part is the interface's own name.
    private static bool ImplementsAHook(ModuleNode module)
        => module.GetImplementedInterfaceNames().Any(written => written[(written.LastIndexOf('.') + 1)..] is var name
            && (string.Equals(name, "IRequestHook", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "IErrorHook", StringComparison.OrdinalIgnoreCase)));

    // the planner of a program's endpoints: services is each '@Service class's (RDWebServiceReader.Distinct), configuration what Program.Run recorded, and
    // schemes those the host's configuration declares (RDWebAuthentication.Read). A registration of Program.Run wins over a '@Service class of its name.
    // Program.Run names the schemes the host declares, no more and no fewer, each of its kind, and each policy's scheme is one of them.
    public static RDWebDispatchPlanner Create(IReadOnlyList<RDWebProgramModule> modules, RDWebApplicationConfiguration configuration,
        IEnumerable<RDWebService> services, ImmutableArray<RDWebScheme> schemes)
    {
        foreach (var named in configuration.AuthenticationSchemes)
        {
            var declared = SchemeOf(schemes, named.Name) ?? throw Refused(RDWebResources.Startup_SchemeNotDeclared, named.Name, RDWebAuthentication.Section);
            if (!string.Equals(declared.Kind.ToString(), named.Kind, StringComparison.OrdinalIgnoreCase))
            {
                throw Refused(RDWebResources.Startup_SchemeOfAnotherKind, named.Name, named.Kind, declared.Kind);
            }
        }

        if (schemes.FirstOrDefault(scheme => !configuration.AuthenticationSchemes.Any(named
            => string.Equals(named.Name, scheme.Name, StringComparison.OrdinalIgnoreCase))) is { } unnamed)
        {
            throw Refused(RDWebResources.Startup_SchemeNotNamed, unnamed.Name);
        }

        var defaultScheme = RDWebAuthentication.DefaultOf(schemes);
        var policies = new Dictionary<string, AuthorizationPolicy>(StringComparer.OrdinalIgnoreCase);
        foreach (var policy in configuration.Policies)
        {
            policies[policy.Name] = PolicyOf(policy, schemes);
        }

        var makers = new Dictionary<string, Maker>(StringComparer.OrdinalIgnoreCase);
        foreach (var service in services)
        {
            var module = ModuleOf(modules, service.ClassName)!;
            makers[service.Name] = new Maker(service.Name, service.Lifetime, module.Name,
                service.IsPredeclared ? FunctionOf(module, RDWebServiceReader.DefaultFactory, service.ClassName).Name : null);
        }

        foreach (var registration in configuration.Services)
        {
            // a parameter names a service by the last part of its type, so that part is the service's name.
            var service = RDWebServiceNames.LastPartOf(registration.Name);
            makers[service] = MakerOf(modules, registration with { Name = service });
        }

        var planner = new RDWebDispatchPlanner(modules, configuration, makers, policies, defaultScheme,
            schemes.ToFrozenDictionary(scheme => scheme.Name, scheme => scheme.Claims, StringComparer.Ordinal));
        planner._exceptionHandler = planner.ExceptionHandlerOf();
        return planner;
    }

    // the function Program.Run names as the exception handler, checked at startup, so that no error is where a wrong one is found: a public Function of a
    // standard module As RDWeb.Result, given an RDWeb.RequestContext, a Long and a String. Its parameters' names are its own.
    private RDWebExceptionHandler? ExceptionHandlerOf()
    {
        if (_configuration.ExceptionHandler is not { } named)
        {
            return null;
        }

        var (module, function) = StandardFunctionOf(_modules, named);
        var parameters = function.Children.OfType<ParameterDeclarationNode>().ToArray();
        var isProgramType = RDWebParameters.ProgramTypesOf(_moduleNames, module.SyntaxTree);
        return RDWebParameters.ReturnsResult(function, isProgramType)
            && parameters is [var request, var number, var description]
            && RDWebParameters.IsRequestContext(request, isProgramType)
            && IsDeclared(module, number, VBTypeNames.VBLong)
            && IsDeclared(module, description, VBTypeNames.VBString)
                ? new RDWebExceptionHandler(module.Name, function.Name, request.Name, number.Name, description.Name)
                : throw Refused(RDWebResources.Startup_ExceptionHandlerShape, $"{module.Name}.{function.Name}");
    }

    private static bool IsDeclared(RDWebProgramModule module, ParameterDeclarationNode parameter, string type)
        => string.Equals(module.SyntaxTree!.GetDeclaredTypeName(parameter), type, StringComparison.OrdinalIgnoreCase);

    // how a service Program.Run registers is made: by the function it names, Module.Function, or, for a class, by the class's Create, on its default
    // instance, or with New when the class has no Create that makes its object. A class is named by its default instance or in text. An object that is the
    // service is one of a class that holds no state: the object of Run's machine reaches no other, and New makes one like it.
    private static Maker MakerOf(IReadOnlyList<RDWebProgramModule> modules, RDWebRegistration registration)
    {
        if (registration.Kind is RDWebFactoryKind.Text && RDWebServiceNames.IsOfFunction(registration.Factory))
        {
            var (standard, named) = StandardFunctionOf(modules, registration.Factory);
            return new Maker(registration.Name, registration.Lifetime, standard.Name, named.Name);
        }

        const string Run = $"{RDWebStartup.ProgramModule}.{RDWebStartup.RunProcedure}";
        if (RDWebServiceNames.ClassOf(modules, registration.Factory) is not { } module)
        {
            throw Refused(RDWebResources.Startup_NoFunction, registration.Factory, Run);
        }

        if (!RDWebServiceNames.IsOfType(module.SyntaxTree!, module.Name, registration.Name))
        {
            throw Refused(RDWebResources.Service_NotItsType, module.Name, registration.Name);
        }

        var isInstance = registration.Kind is RDWebFactoryKind.Instance;
        if (isInstance && module.SyntaxTree!.IsStateful())
        {
            throw Refused(RDWebResources.Startup_InstanceState, module.Name);
        }

        if (!isInstance && RDWebServiceNames.HasCreateWithoutInstance(module))
        {
            throw Refused(RDWebResources.Startup_CreateWithoutInstance, module.Name);
        }

        return new Maker(registration.Name, registration.Lifetime, module.Name,
            !isInstance && module.SyntaxTree!.IsPredeclared() && module.HasProcedure(RDWebServiceReader.DefaultFactory)
                ? FunctionOf(module, RDWebServiceReader.DefaultFactory, Run).Name
                : null);
    }

    private static RDWebScheme? SchemeOf(ImmutableArray<RDWebScheme> schemes, string name)
        => schemes.FirstOrDefault(scheme => string.Equals(scheme.Name, name, StringComparison.OrdinalIgnoreCase));

    // a policy of Program.Run: a signed-in user with its role and its claim, of its value when it gives one. A policy that names a scheme requires that
    // scheme's user; one that names none takes the schemes ASP.NET Core gives the endpoint.
    private static AuthorizationPolicy PolicyOf(RDWebPolicy policy, ImmutableArray<RDWebScheme> schemes)
    {
        var builder = policy.Scheme.Length == 0
            ? new AuthorizationPolicyBuilder()
            : new AuthorizationPolicyBuilder(SchemeOf(schemes, policy.Scheme)?.Name
                ?? throw Refused(RDWebResources.Startup_PolicySchemeNotNamed, policy.Name, policy.Scheme));
        builder.RequireAuthenticatedUser();
        if (policy.RequiredRole.Length > 0)
        {
            builder.RequireRole(policy.RequiredRole);
        }

        if (policy.RequiredClaim.Length > 0)
        {
            builder = policy.ClaimValue.Length > 0 ? builder.RequireClaim(policy.RequiredClaim, policy.ClaimValue) : builder.RequireClaim(policy.RequiredClaim);
        }

        return builder.Build();
    }

    // the startup checks of an endpoint's '@Authorize, so that no request is where one is found: each policy it names is one Program.Run adds, and,
    // unless '@AllowAnonymous lets any request through, there is a scheme: one a policy names, or the default scheme.
    private void CheckAuthorization(RDWebEndpoint endpoint)
    {
        var owner = $"{endpoint.ModuleName}.{endpoint.ProcedureName}";
        var namesAScheme = false;
        foreach (var name in endpoint.AuthorizePolicies.Where(name => !string.IsNullOrWhiteSpace(name)))
        {
            var policy = _policies.GetValueOrDefault(name) ?? throw Refused(RDWebResources.Startup_PolicyNotAdded, owner, name);
            namesAScheme |= policy.AuthenticationSchemes.Count > 0;
        }

        if (endpoint.AuthorizePolicies.Length > 0 && !endpoint.AllowsAnonymous && !namesAScheme && _defaultScheme is null)
        {
            throw Refused(RDWebResources.Startup_NoDefaultScheme, owner);
        }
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
            guards.Add(new ProgramCall($"filter:{index}", module.Name, function.Name, ArgumentsOf(plan, module, function, $"{module.Name}.{function.Name}", [])));
        }

        var controller = ModuleOf(_modules, endpoint.ModuleName)!;
        ProgramFactoryCall? factory = null;
        if (controller.IsClass && controller.SyntaxTree!.IsPredeclared())
        {
            // the endpoints were read first, which refused a '@ControllerFactory whose arguments do not match its declaration (RDWebEndpointReader.Read).
            var named = controller.Parse.GetModuleAnnotations(RDWebAnnotations.Catalogue)
                .FirstOrDefault(annotation => annotation.IsNamed(RDWebAnnotations.ControllerFactory)) is { } annotation
                ? RDWebAnnotationArguments.TextOf(annotation, "Factory")
                : null;
            var name = named is { Length: > 0 } ? named : RDWebServiceReader.DefaultFactory;
            var function = FunctionOf(controller, name, controller.Name);
            factory = new ProgramFactoryCall(function.Name, ArgumentsOf(plan, controller, function, $"{controller.Name}.{function.Name}", []));
        }

        var invocation = new ProgramInvocation(endpoint.ModuleName, endpoint.ProcedureName, ImmutableDictionary<string, JsonNode?>.Empty)
        {
            ProcedureArguments = [.. endpoint.ContextParameters.Select(parameter => new ProgramCallArgument(parameter,
                endpoint.ConfigurationParameters.Contains(parameter) ? ConfigurationOf(plan) : RDWebDispatch.RequestCall))],
            Guards = guards.ToImmutable(),
            Factory = factory,
            BeforeProcedure = controller.IsClass ? new ProgramHookCall("RDWeb.IRequestHook", "OnRequest", [Request("request")]) : null,
            OnError = controller.IsClass
                ? new ProgramHookCall("RDWeb.IErrorHook", "OnError",
                    [Request("request"), new ProgramErrorArgument("number", ProgramErrorPart.Number),
                        new ProgramErrorArgument("description", ProgramErrorPart.Description)])
                : null,
            ResultCalls = [RDWebDispatch.ResponseOf()],
        };
        CheckAuthorization(endpoint);
        return new RDWebDispatch(invocation, plan.Calls.ToImmutable(), _claims, _exceptionHandler);

        static ProgramCallArgument Request(string parameter) => new(parameter, RDWebDispatch.RequestCall);
    }

    // the calls of one endpoint's run, each named once: a scoped service's by its name, a singleton's by its name, a transient one's by its name and a count.
    private sealed class Plan
    {
        public ImmutableArray<ProgramCall>.Builder Calls { get; } = ImmutableArray.CreateBuilder<ProgramCall>();

        public HashSet<string> Named { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int Transients { get; set; }
    }

    // the call of the host's configuration, planned once, before the first call that is given it.
    private static string ConfigurationOf(Plan plan)
    {
        if (plan.Named.Add(RDWebDispatch.ConfigurationCall))
        {
            plan.Calls.Add(new ProgramCall(RDWebDispatch.ConfigurationCall, RDWebDispatch.RequestsModule, RDWebDispatch.ConfigurationFunction, []));
        }

        return RDWebDispatch.ConfigurationCall;
    }

    // a function's arguments: each parameter given the service its declared type names. needing is the chain of services being made, which the function is
    // the factory of the last of, for a cycle and for a singleton's.
    private ImmutableArray<ProgramArgument> ArgumentsOf(Plan plan, RDWebProgramModule module, MemberDeclarationNode function, string owner,
        ImmutableArray<Maker> needing)
        => [.. function.Children.OfType<ParameterDeclarationNode>()
            .Select(parameter => (ProgramArgument)new ProgramCallArgument(parameter.Name, CallOf(plan, module, parameter, owner, needing)))];

    // the call whose value a parameter is given, planned when it is not yet.
    private string CallOf(Plan plan, RDWebProgramModule module, ParameterDeclarationNode parameter, string owner, ImmutableArray<Maker> needing)
    {
        if (RDWebParameters.ObjectTypeOf(module.SyntaxTree!, parameter) is not { } type)
        {
            throw Refused(RDWebResources.Startup_NonObjectParameter, parameter.Name, owner);
        }

        var singleton = needing.FirstOrDefault(maker => maker.Lifetime is RDWebServiceLifetime.Singleton);
        var isProgramType = RDWebParameters.ProgramTypesOf(_moduleNames, module.SyntaxTree);
        if (RDWebParameters.IsRequestContext(parameter, isProgramType))
        {
            return singleton is null ? RDWebDispatch.RequestCall : throw Refused(RDWebResources.Startup_SingletonTakesShorterLived, singleton.Name,
                RDWebParameters.RequestContext);
        }

        // the same for every request, so a singleton is given it too.
        if (RDWebParameters.IsConfiguration(parameter, isProgramType))
        {
            return ConfigurationOf(plan);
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

        ImmutableArray<ProgramArgument> arguments = [];
        if (maker.Procedure is { } procedure)
        {
            var made = ModuleOf(_modules, maker.Module)!;
            arguments = ArgumentsOf(plan, made, FunctionOf(made, procedure, maker.Module), $"{maker.Module}.{procedure}", needing.Add(maker));
        }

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
        => RDWebServiceNames.FunctionOf(modules, named)
            ?? throw Refused(RDWebResources.Startup_NoFunction, named, $"{RDWebStartup.ProgramModule}.{RDWebStartup.RunProcedure}");

    private static RDWebStartupException Refused(string format, params object[] arguments)
        => new(string.Format(CultureInfo.CurrentUICulture, format, arguments));
}
