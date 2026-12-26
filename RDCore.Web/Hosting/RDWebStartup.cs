using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Services;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;

namespace RDCore.Web.Hosting;

// what a registration's factory was given as: a text, the default instance of a class, which stands for its class, or an object that is the service.
internal enum RDWebFactoryKind
{
    Text,
    Class,
    Instance,
}

// a service Program.Run registers: its name, its lifetime, and what makes one: the text of a class or a Module.Function, or the class of the object given.
internal sealed record class RDWebRegistration(string Name, RDWebServiceLifetime Lifetime, string Factory, RDWebFactoryKind Kind);

// an authentication scheme Program.Run names: its kind, as the builder names it (RDWebAuthenticationKind), and its name.
internal sealed record class RDWebNamedScheme(string Kind, string Name);

// a policy Program.Run adds: a signed-in user, of its scheme when it names one, who has the role and the claim it requires, when it requires them, and
// the claim's value, when it gives one.
internal sealed record class RDWebPolicy(string Name, string RequiredRole, string RequiredClaim, string ClaimValue, string Scheme);

// what Program.Run recorded with its builder: services, filters (each a Module.Function), authentication schemes and policies, each in the order it was added,
// and the exception handler.
internal sealed record class RDWebApplicationConfiguration(
    ImmutableArray<RDWebRegistration> Services, ImmutableArray<string> Filters, ImmutableArray<RDWebNamedScheme> AuthenticationSchemes,
    ImmutableArray<RDWebPolicy> Policies)
{
    // the Module.Function that answers a run-time error no controller answered; null when Program.Run names none.
    public string? ExceptionHandler { get; init; }

    // a program without Program.Run: no registration, no filter, no middleware.
    public static RDWebApplicationConfiguration Empty { get; } = new([], [], [], []);
}

// the program's entry point, Program.Run, run once at startup on a machine of its own: the RDWeb library makes the builder from the host's configuration,
// Program.Run records the application's configuration with it, and the library reads it back as JSON.
internal static class RDWebStartup
{
    public const string ProgramModule = "Program";

    public const string RunProcedure = "Run";

    // the RDWeb library's module the host calls at startup, as a call of an invocation names a library's module.
    public const string StartupModule = "RDWeb.Startup";

    // whether the program has an entry point: a public Sub Run of a standard module named Program.
    public static bool HasEntryPoint(IEnumerable<RDWebProgramModule> modules) => EntryPointOf(modules) is not null;

    // Program.Run's invocation: the builder is made first, Program.Run is given it as the parameter it declares, and what it recorded is the invocation's
    // value. A Run that declares no parameter is given none, and records nothing.
    public static ProgramInvocation Invocation(JsonObject configuration, string? builderParameter)
        => new(ProgramModule, RunProcedure, ImmutableDictionary<string, JsonNode?>.Empty)
        {
            Calls = [new ProgramCall("builder", StartupModule, "CreateBuilder",
                [new ProgramValueArgument("configuration", JsonValue.Create(configuration.ToJsonString()))])],
            ProcedureArguments = builderParameter is null ? [] : [new ProgramCallArgument(builderParameter, "builder")],
            ResultCalls = [new ProgramCall("recorded", StartupModule, "Recorded", [new ProgramCallArgument("builder", "builder")])],
        };

    // the entry point, a public Sub Run of the standard module Program; none when the program has none.
    private static MemberDeclarationNode? EntryPointOf(IEnumerable<RDWebProgramModule> modules)
        => modules.Where(module => !module.IsClass && string.Equals(module.Name, ProgramModule, StringComparison.OrdinalIgnoreCase))
            .Select(module => module.PublicSub(RunProcedure)).FirstOrDefault(run => run is not null);

    // runs Program.Run on a machine made for it, which is disposed once it has run; a program without it is configured with nothing.
    public static async Task<RDWebApplicationConfiguration> RunAsync(IComposedProgram program, IReadOnlyList<RDWebProgramModule> modules,
        JsonObject configuration, CancellationToken cancellationToken)
    {
        if (EntryPointOf(modules) is not { } run)
        {
            return RDWebApplicationConfiguration.Empty;
        }

        var parameter = run.Children.OfType<ParameterDeclarationNode>().FirstOrDefault()?.Name;
        ProgramInvocationResult result;
        await using (var machine = await program.CreateMachineAsync(cancellationToken).ConfigureAwait(false))
        {
            result = await machine.InvokeAsync(Invocation(configuration, parameter), cancellationToken).ConfigureAwait(false);
        }

        if (result is not { Outcome: ExecutionOutcome.Completed, HasValue: true })
        {
            throw new RDWebStartupException(string.Format(CultureInfo.CurrentUICulture, RDWebResources.Startup_RunFailed, result.Outcome,
                result.ErrorNumber, result.ErrorMessage));
        }

        return Read(result.Value);
    }

    // what RDWeb.Startup.Recorded returned, the text of its JSON: { services: [{ name, lifetime, factory, class or instance }],
    // filters: [...], authentication: [{ scheme, name }], policies: [{ name, requiredRole, requiredClaim, claimValue, scheme }], exceptionHandler }.
    public static RDWebApplicationConfiguration Read(JsonNode? recorded)
    {
        if (recorded is not JsonValue text || !text.TryGetValue<string>(out var json) || ParsedOrNull(json) is not JsonObject configured)
        {
            throw Unreadable();
        }

        var services = ImmutableArray.CreateBuilder<RDWebRegistration>();
        foreach (var entry in ArrayOf(configured, "services"))
        {
            var name = StringOf(entry, "name");
            var lifetime = Enum.TryParse<RDWebServiceLifetime>(StringOf(entry, "lifetime"), ignoreCase: true, out var parsed) ? parsed : throw Unreadable();
            var registered = entry!.AsObject();
            var (factory, kind) = registered.ContainsKey("instance") ? ("instance", RDWebFactoryKind.Instance)
                : registered.ContainsKey("class") ? ("class", RDWebFactoryKind.Class)
                : ("factory", RDWebFactoryKind.Text);
            services.Add(new RDWebRegistration(name, lifetime, StringOf(entry, factory), kind));
        }

        return new RDWebApplicationConfiguration(services.ToImmutable(),
            [.. ArrayOf(configured, "filters").Select(filter => filter?.GetValueKind() is System.Text.Json.JsonValueKind.String
                ? filter.GetValue<string>() : throw Unreadable())],
            [.. ArrayOf(configured, "authentication").Select(entry => new RDWebNamedScheme(StringOf(entry, "scheme"), StringOf(entry, "name")))],
            [.. ArrayOf(configured, "policies").Select(entry => new RDWebPolicy(StringOf(entry, "name"), StringOf(entry, "requiredRole"),
                StringOf(entry, "requiredClaim"), StringOf(entry, "claimValue"), StringOf(entry, "scheme")))])
        {
            ExceptionHandler = configured.ContainsKey("exceptionHandler") && StringOf(configured, "exceptionHandler") is { Length: > 0 } handler
                ? handler
                : null,
        };
    }

    // a Collection the library recorded, which is a JSON array; an empty one is an empty array.
    private static JsonArray ArrayOf(JsonObject configured, string name) => configured[name] as JsonArray ?? throw Unreadable();

    private static string StringOf(JsonNode? entry, string name)
        => entry is JsonObject values && values[name]?.GetValueKind() is System.Text.Json.JsonValueKind.String
            ? values[name]!.GetValue<string>()
            : throw Unreadable();

    private static JsonNode? ParsedOrNull(string json)
    {
        try
        {
            return JsonNode.Parse(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static RDWebStartupException Unreadable() => new(RDWebResources.Startup_RecordedUnreadable);
}
