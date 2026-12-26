using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using RDCore.Runtime.Hosting;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using RDCore.Web.Runtime;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The host's configuration as a request's run is given it, by a parameter declared <c>As RDWeb.Configuration</c>: which parameters are, and what it holds.
/// RDWeb writes none of its values to a request's answer or its log lines, to the OpenAPI document, or to the startup error of a <c>Program.Run</c> that
/// fails. The program's machines are the test's: they answer as the program would, and keep what they were asked to run. What
/// the object answers is <c>RDWebCallProviderTests</c>'. It is served in memory, with no socket.
/// </summary>
[TestClass]
public sealed class RDWebHostConfigurationTests
{
    private const string SecretKey = "RDWebTests:ApiKey";
    private const string Secret = "ConfigurationSecretQ51";

    // the run's call that gives the configuration, as Described writes a call.
    private const string ConfigurationCall = "configuration RDWeb.Requests.HostConfiguration()";

    private static readonly ModuleDocument.Parameter Configuration = new("settings", "Configuration", "RDWeb");

    public TestContext TestContext { get; set; } = null!;

    private static ModuleDocument EntryPoint()
        => ModuleDocument.Standard("Program").Sub("Run", new ModuleDocument.Parameter("builder", "WebApplicationBuilder", "RDWeb"));

    // a program of the modules, whose machines answer Program.Run with what a builder records once record has run, and each request with answer.
    private static ScriptedProgram Program(Action<RDWebApplicationBuilder> record, Func<ProgramInvocation, ProgramInvocationResult> answer,
        params ModuleDocument[] modules)
    {
        var builder = new RDWebApplicationBuilder(RDWebConfiguration.Of(null));
        record(builder);
        var recorded = builder.Recorded();
        return new(() => new ScriptedMachine(invocation => IsStartup(invocation)
            ? ProgramInvocationResult.Returned(JsonValue.Create(recorded))
            : answer(invocation)), [.. modules.Select(module => module.Build())]);
    }

    private static bool IsStartup(ProgramInvocation invocation) => invocation.Module == RDWebStartup.ProgramModule;

    // ResponseOf's reading of a value that is not a result.
    private static ProgramInvocationResult Done(ProgramInvocation invocation)
        => ProgramInvocationResult.Returned(new JsonObject { ["IsResult"] = false, ["Body"] = "done" });

    private static ProgramInvocation[] RequestsOf(ScriptedProgram program)
        => [.. program.Made.SelectMany(machine => machine.Invocations).Where(invocation => !IsStartup(invocation))];

    private string _environment = "Production";

    private async Task<RDWebHostApplication> StartAsync(ScriptedProgram program, Action<ComposedProgramOptions>? loaded = null, RecordedLog? log = null,
        params string[] args)
    {
        var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", "app.rdcomposition", .. args], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = _environment,
            },
            (_, options, _) =>
            {
                loaded?.Invoke(options);
                return Task.FromResult<IComposedProgram>(program);
            },
            TestContext.CancellationToken, new InMemoryFileProvider(),
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Logging.ClearProviders();
                if (log is not null)
                {
                    builder.Logging.AddProvider(log).AddFilter<RecordedLog>(_ => true);
                }
            });
        await host.Application.StartAsync(TestContext.CancellationToken);
        return host;
    }

    private async Task<string> SendAsync(RDWebHostApplication host, HttpMethod method, string path, HttpStatusCode expected, string? json = null)
    {
        using var client = host.Application.GetTestClient();
        using var message = new HttpRequestMessage(method, path);
        if (json is not null)
        {
            message.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(message, TestContext.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);
        Assert.AreEqual(expected, response.StatusCode, body);
        return $"{response.Headers}{response.Content.Headers}{body}";
    }

    // name Module.Function(parameter=call, ...).
    private static string Described(ProgramCall call) => $"{call.Name} {call.Module}.{call.Procedure}({Described(call.Arguments)})";

    private static string Described(IEnumerable<ProgramArgument> arguments)
        => string.Join(", ", arguments.Select(argument
            => argument is ProgramCallArgument { Call: var call } ? $"{argument.Parameter}={call}" : argument.Parameter));

    [TestMethod]
    public async Task EachParameterRDWebGivesByItsType_IsGivenTheConfiguration_FromOneCallOfTheRun()
    {
        var program = Program(
            builder =>
            {
                builder.Services.Registrations.Add(("IOptions", "Scoped", "Services.MakeOptions", "factory"));
                builder.Services.Registrations.Add(("IClock", "Singleton", "Services.MakeClock", "factory"));
                builder.Filters.Add("Filters.Audit");
            },
            Done, EntryPoint(),
            ModuleDocument.Standard("Services").Function("MakeOptions", Configuration).Function("MakeClock", Configuration),
            ModuleDocument.Standard("Filters").Function("Audit", Configuration),
            ModuleDocument.Class("Mailer").Predeclared().Annotation(RDWebAnnotations.Service).Function("Create", Configuration),
            ModuleDocument.Class("OrdersController").Predeclared().Annotation(RDWebAnnotations.Controller, "api/orders")
                .Function("Create", Configuration, new("options", "IOptions"), new("clock", "IClock"), new("mailer", "Mailer"))
                .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new("id", "Long"), Configuration));
        await using var host = await StartAsync(program);

        await SendAsync(host, HttpMethod.Get, "api/orders/7", HttpStatusCode.OK);

        var run = RequestsOf(program).Single();
        run.Validate();
        CollectionAssert.AreEqual(
            new[]
            {
                "request RDWeb.Requests.ContextOf(request)",
                ConfigurationCall,
                "scoped:IOptions Services.MakeOptions(settings=configuration)",
                "singleton:IClock Services.MakeClock(settings=configuration)",
                "scoped:Mailer Mailer.Create(settings=configuration)",
            },
            run.Calls.Select(Described).ToArray(), "a service's function, a singleton's too, and a service class's Create");
        Assert.AreEqual("filter:0 Filters.Audit(settings=configuration)", Described(run.Guards.Single()));
        Assert.AreEqual("settings=configuration, options=scoped:IOptions, clock=singleton:IClock, mailer=scoped:Mailer", Described(run.Factory!.Arguments));
        Assert.AreEqual("settings=configuration", Described(run.ProcedureArguments), "the action's own parameter");
    }

    // a program with nothing else that needs RDWeb's dispatch: the parameter alone does.
    [TestMethod]
    public async Task AnActionsConfiguration_IsBoundFromNeitherTheQueryNorTheBody()
    {
        var program = Program(_ => { }, Done,
            ModuleDocument.Standard("Orders").Annotation(RDWebAnnotations.Controller, "api").Member("Place", MemberKind.Function,
                [(RDWebAnnotations.HttpPost, ["orders"])], Configuration, new("order", "Variant")));
        await using var host = await StartAsync(program);

        await SendAsync(host, HttpMethod.Post, "api/orders?settings=mine", HttpStatusCode.OK, """{ "item": "duck" }""");

        var run = RequestsOf(program).Single();
        CollectionAssert.AreEqual(new[] { "order" }, run.Arguments.Keys.ToArray());
        Assert.AreEqual("duck", (string?)run.Arguments["order"]?["item"], "the body is the first parameter that the request binds");
        Assert.AreEqual("settings=configuration", Described(run.ProcedureArguments));
        Assert.AreEqual(ConfigurationCall, Described(run.Calls[^1]));
    }

    // as with RequestContext, a module of the program wins over the library's class for the name alone, and a registration of that name does not.
    [TestMethod]
    [DataRow("class", null, "scoped:Configuration", "settings", DisplayName = "the program's own class, by its name")]
    [DataRow("class", "RDWeb", "configuration", null, DisplayName = "the library's, qualified, though the program has a class of that name")]
    [DataRow("Enum of another module", null, "configuration", null, DisplayName = "the library's, by its name, though another module has an Enum of that name")]
    [DataRow(null, null, "configuration", null, DisplayName = "the library's, by its name, though a registration has that name")]
    public async Task AParameterAsConfiguration_IsTheLibrarys_UnlessItNamesATypeOfTheProgram(string? own, string? qualifier, string given, string? body)
    {
        var settings = new ModuleDocument.Parameter("settings", "Configuration", qualifier);
        List<ModuleDocument> modules =
        [
            EntryPoint(), ModuleDocument.Standard("Services").Function("MakeConfiguration"),
            ModuleDocument.Class("OrdersController").Predeclared().Annotation(RDWebAnnotations.Controller, "api/orders").Function("Create", settings)
                .Member("Place", MemberKind.Function, [(RDWebAnnotations.HttpPost, [])], settings),
        ];
        if (own is not null)
        {
            modules.Add(own is "class"
                ? ModuleDocument.Class("Configuration")
                : ModuleDocument.Standard("Kinds").DeclaredType("Configuration", MemberKind.Enum));
        }

        var program = Program(builder => builder.Services.Registrations.Add(("Configuration", "Scoped", "Services.MakeConfiguration", "factory")), Done, [.. modules]);
        await using var host = await StartAsync(program);

        await SendAsync(host, HttpMethod.Post, "api/orders", HttpStatusCode.OK, "{}");

        Assert.AreEqual($"settings={given}", Described(RequestsOf(program).Single().Factory!.Arguments));
        Assert.AreEqual(body, host.Endpoints.Single().BodyParameter, "an action's parameter follows the same rule: its own class is the body's");
    }

    // a machine of the pool is reset between two requests, and a kept one is not: each request asks for the configuration again, and is given it.
    [TestMethod]
    [DataRow(false, DisplayName = "on a machine of the pool")]
    [DataRow(true, DisplayName = "on a kept machine")]
    public async Task EachRequestOfAMachine_IsGivenTheConfiguration(bool kept)
    {
        var controller = ModuleDocument.Standard("Games").Annotation(RDWebAnnotations.Controller, kept ? "api/{game}" : "api/chess");
        if (kept)
        {
            controller.Annotation(RDWebAnnotations.KeptMachine, "game");
        }

        (string, string[])[] making = kept
            ? [(RDWebAnnotations.NewMachine, []), (RDWebAnnotations.HttpPost, ["new"])]
            : [(RDWebAnnotations.HttpPost, ["new"])];
        controller.Blank().Member("Start", MemberKind.Function, making, Configuration)
            .Member("State", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["state"])], Configuration);
        var program = Program(_ => { }, Done, controller);
        await using var host = await StartAsync(program, args: ["--RDWeb:Pool:MaxMachines", "1"]);

        await SendAsync(host, HttpMethod.Post, "api/chess/new", HttpStatusCode.OK);
        await SendAsync(host, HttpMethod.Get, "api/chess/state", HttpStatusCode.OK);

        var machine = program.Made.Single(made => !made.Invocations.IsEmpty);
        Assert.HasCount(2, machine.Invocations, "one machine ran both requests");
        foreach (var run in machine.Invocations)
        {
            Assert.AreEqual("settings=configuration", Described(run.ProcedureArguments), run.Procedure);
            Assert.AreEqual(ConfigurationCall, Described(run.Calls[^1]), run.Procedure);
        }
    }

    // the library's factory, which every machine of the program is given, holds what Program.Run's builder was given, and keeps it.
    [TestMethod]
    public async Task TheConfiguration_HasWhatProgramRunsBuilderHas_AsTheHostStarted()
    {
        ComposedProgramOptions? options = null;
        var program = Program(_ => { }, Done, EntryPoint(),
            ModuleDocument.Class("OrdersController").Predeclared().Annotation(RDWebAnnotations.Controller, "api/orders").Function("Create", Configuration)
                .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, [])]));
        await using var host = await StartAsync(program, loaded => options = loaded, args: ["--RDWebTests:Name", "Duck shop"]);
        var builder = (ProgramValueArgument)program[0].Invocations.Single().Calls.Single().Arguments.Single();
        var given = JsonNode.Parse(builder.Value!.GetValue<string>())!.AsObject();

        host.Application.Configuration["RDWebTests:Name"] = "Goose shop";

        var configuration = ((RDWebLibraryFactory)options!.ExtensionLibraries!.Single().Factory).Configuration;
        Assert.AreEqual("Duck shop", configuration.Item("rdwebtests:name"), "a setting that changes once the host has started is not read again");
        foreach (var (key, value) in given)
        {
            Assert.AreEqual(value!.GetValue<string>(), configuration.Item(key), $"{key}, as Program.Run reads it");
        }

        Assert.IsFalse(given.ContainsKey("RDWebTests"), "a section has no value of its own, and the host leaves it out");
        Assert.IsNull(configuration.Item("RDWebTests"));
    }

    // the machine's verbose text of an error quotes the arguments of the call that failed: here, one that has the setting.
    // in Development, whose 500 has the error's description, and in Production, whose 500 has none.
    [TestMethod]
    [DataRow("Development")]
    [DataRow("Production")]
    public async Task RDWeb_WritesNoSettingsValue_InAnAnswer_ALogLine_OrTheOpenApiDocument(string environment)
    {
        _environment = environment;
        ComposedProgramOptions? options = null;
        var log = new RecordedLog();
        var program = Program(_ => { },
            invocation => invocation.Procedure == "Fail"
                ? ProgramInvocationResult.RuntimeError(13, "Type mismatch", "VBR00013") with { ErrorVerbose = $"Connect(\"{Secret}\")" }
                : Done(invocation),
            EntryPoint(),
            ModuleDocument.Class("OrdersController").Predeclared().Annotation(RDWebAnnotations.Controller, "api/orders").Function("Create", Configuration)
                .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new("id", "Long"), Configuration)
                .Member("Fail", MemberKind.Function, [(RDWebAnnotations.HttpPost, ["fail"])], Configuration));
        await using var host = await StartAsync(program, loaded => options = loaded, log, $"--{SecretKey}", Secret, "--RDWeb:OpenApi", "true");
        Assert.AreEqual(Secret, ((RDWebLibraryFactory)options!.ExtensionLibraries!.Single().Factory).Configuration.Item(SecretKey), "RD-VBA can read it");

        var answer = await SendAsync(host, HttpMethod.Get, "api/orders/7", HttpStatusCode.OK);
        var error = await SendAsync(host, HttpMethod.Post, "api/orders/fail", HttpStatusCode.InternalServerError);
        var document = await SendAsync(host, HttpMethod.Get, RDWebOpenApi.DocumentPath, HttpStatusCode.OK);

        Assert.DoesNotContain(Secret, answer);
        Assert.AreEqual(environment is "Development", error.Contains("Type mismatch", StringComparison.Ordinal), error);
        Assert.DoesNotContain(Secret, error);
        Assert.Contains("OrdersController_GetOrder", document);
        Assert.DoesNotContain(Secret, document);
        Assert.DoesNotContain("settings", document, "the parameter is none of the request's");

        var logged = string.Join('\n', log.Lines);
        Assert.Contains("api/orders/fail", logged, "the log has the requests");
        Assert.DoesNotContain(Secret, logged);
    }

    [TestMethod]
    public async Task AProgramRunThatFails_IsAStartupErrorWithNoSettingsValue_ThoughTheErrorsVerboseTextHasIt()
    {
        var program = new ScriptedProgram(
            () => new ScriptedMachine(_ => ProgramInvocationResult.RuntimeError(5, "Invalid procedure call or argument", "VBR00005")
                with { ErrorVerbose = $"CreateBuilder(\"{Secret}\")" }),
            [EntryPoint().Build()]);

        var exception = await Assert.ThrowsExactlyAsync<RDWebStartupException>(() => StartAsync(program, args: [$"--{SecretKey}", Secret]));

        Assert.Contains("Invalid procedure call or argument", exception.Message);
        Assert.DoesNotContain(Secret, exception.ToString());
    }

    // every line of every category, whatever the host's settings say of its level.
    private sealed class RecordedLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Enqueue($"{formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }
}
