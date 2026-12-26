using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RDCore.Runtime.Hosting;
using RDCore.SDK.Model;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Symbols;
using RDCore.SDK.Model.Symbols.Abstract;
using RDCore.SDK.Model.Symbols.VBProject;
using RDCore.SDK.Model.Types;
using RDCore.SDK.Model.Types.Complex;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Workspace;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using RDCore.Web.Runtime;
using RDCore.Web.Tests.Hosting;
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The host's application (<see cref="RDWebHostApplication"/>): it serves its <c>wwwroot</c> folder, the page that calls an endpoint at its root, and, given a
/// composition, the endpoints of the program's controller modules. The program is the test's: the loader it gives returns it.
/// </summary>
[TestClass]
public sealed class RDWebHostApplicationTests
{
    private static readonly Uri Greetings = new("file:///c:/app/Greetings.bas");

    private static readonly Uri Games = new("file:///c:/app/GamesController.cls");

    public TestContext TestContext { get; set; } = null!;

    // the host built with the arguments given, its program loaded by the test's loader; its application is started by the test.
    private Task<RDWebHostApplication> CreateAsync(Func<string, ComposedProgramOptions, CancellationToken, Task<IComposedProgram>> load,
        params string[] args)
        => RDWebHostApplication.CreateAsync(
            new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production" }, load,
            TestContext.CancellationToken, new InMemoryFileProvider());

    private static Func<string, ComposedProgramOptions, CancellationToken, Task<IComposedProgram>> Returns(IComposedProgram program)
        => (_, _, _) => Task.FromResult(program);

    private static readonly Func<string, ComposedProgramOptions, CancellationToken, Task<IComposedProgram>> NoLoad
        = (_, _, _) => throw new AssertFailedException("no composition is given");

    private Task<RunningApplication> StartAsync(RDWebHostApplication host)
    {
        host.Application.Urls.Add("http://127.0.0.1:0");
        return RunningApplication.StartAsync(host.Application, _ => { }, TestContext.CancellationToken);
    }

    private static ScriptedProgram Program(Func<ProgramInvocation, ProgramInvocationResult> answer, params RDCoreDocument[] documents)
        => new(() => new ScriptedMachine(answer), documents);

    [TestMethod]
    public async Task TheRoot_ServesThePage_WhichLoadsItsScript()
    {
        await using var host = await CreateAsync(NoLoad);
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync("/", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("text/html", response.Content.Headers.ContentType?.MediaType);
        StringAssert.Contains(await response.Content.ReadAsStringAsync(TestContext.CancellationToken), "<script src=\"app.js\">");
    }

    [TestMethod]
    public async Task ThePagesScript_IsServed()
    {
        await using var host = await CreateAsync(NoLoad);
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync("app.js", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("text/javascript", response.Content.Headers.ContentType?.MediaType);
    }

    [TestMethod]
    public async Task WithoutAComposition_TheHostLoadsNoProgram_AndServesNoEndpoint()
    {
        await using var host = await CreateAsync(NoLoad);

        Assert.IsEmpty(host.Endpoints);
    }

    [TestMethod]
    public async Task AComposition_IsLoadedFromItsFullPath_WithTheHostAsItsMachinesExternalHost_AndItsControllersEndpointsAreServed()
    {
        string? loadedPath = null;
        ComposedProgramOptions? loadedWith = null;
        var program = Program(_ => ProgramInvocationResult.Returned(JsonValue.Create("Hello!")),
            ControllerDocument.Of(Greetings, "api", null, new ControllerDocument.Action("Hello", RDWebAnnotations.HttpGet, "hello")));
        await using var host = await CreateAsync((path, options, _) =>
        {
            (loadedPath, loadedWith) = (path, options);
            return Task.FromResult<IComposedProgram>(program);
        }, "--RDWeb:Composition", "NavalBattle.rdcomposition");
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync("api/hello", TestContext.CancellationToken);

        Assert.AreEqual(Path.GetFullPath("NavalBattle.rdcomposition"), loadedPath);
        Assert.AreEqual(ProgramExternalHost.Executable, loadedWith?.ExternalHost);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("\"Hello!\"", await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
        var invocation = program.Made.Single().Invocations.Single();
        Assert.AreEqual("Greetings.Hello", $"{invocation.Module}.{invocation.Procedure}");
    }

    // the document is the endpoints' with the program's schemas, its references to the document's components, titled with the composition's name.
    [TestMethod]
    public async Task TheOpenApiDocument_IsServed_WithTheProgramsSchemas()
    {
        var root = new Uri("file:///c:/app/");
        var hello = new VBFunctionMemberSymbol(root, Greetings, "Hello", ScopeKind.Module, SymbolKindExt.Function, VBStringType.TypeInfo,
            new SourceRange(0, 0, 0, 10), new SourceRange(0, 0, 0, 10), AccessModifier.Public);
        string? asked = null;
        var program = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()),
            [ControllerDocument.Of(Greetings, "api", null, new ControllerDocument.Action("Hello", RDWebAnnotations.HttpGet, "hello"))])
        {
            Schemas = prefix =>
            {
                asked = prefix;
                return new ProgramJsonSchemas((module, procedure) => $"{module}.{procedure}" == "Greetings.Hello" ? hello : null, _ => null, prefix);
            },
        };
        await using var host = await CreateAsync(Returns(program), "--RDWeb:Composition", "NavalBattle.rdcomposition", "--RDWeb:OpenApi", "true");
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync(RDWebOpenApi.DocumentPath.TrimStart('/'), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("application/json", response.Content.Headers.ContentType?.MediaType);
        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.CancellationToken))!;
        Assert.AreEqual("NavalBattle", document["info"]!["title"]!.GetValue<string>());
        Assert.AreEqual(RDWebOpenApi.SchemaPrefix, asked);
        Assert.IsTrue(JsonNode.DeepEquals(new JsonSchemaSet(_ => null).SchemaOf(VBStringType.TypeInfo),
            document["paths"]!["/api/hello"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]));
    }

    // the first reading of the program's symbols fails or is canceled: the next request makes the document again, and it is kept from then on.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task TheOpenApiDocument_IsMadeAgain_AfterItFailed(bool canceled)
    {
        var calls = 0;
        var program = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()),
            [ControllerDocument.Of(Greetings, "api", null, new ControllerDocument.Action("Hello", RDWebAnnotations.HttpGet, "hello"))])
        {
            Schemas = prefix => ++calls > 1
                ? new ProgramJsonSchemas((_, _) => null, _ => null, prefix)
                : throw (canceled ? new OperationCanceledException() : new InvalidOperationException()),
        };
        await using var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", "app.rdcomposition", "--RDWeb:OpenApi", "true"], ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = "Production",
            },
            Returns(program), TestContext.CancellationToken, new InMemoryFileProvider(), builder => builder.WebHost.UseTestServer());
        await host.Application.StartAsync(TestContext.CancellationToken);
        using var client = host.Application.GetTestClient();

        // the test server gives its client the failure that a visitor sees as a 500.
        await Assert.ThrowsAsync<Exception>(() => client.GetAsync(RDWebOpenApi.DocumentPath, TestContext.CancellationToken));
        Assert.AreEqual(1, calls, "the first request read the symbols");
        using var second = await client.GetAsync(RDWebOpenApi.DocumentPath, TestContext.CancellationToken);
        using var third = await client.GetAsync(RDWebOpenApi.DocumentPath, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, third.StatusCode);
        Assert.AreEqual(2, calls, "a document that was made is kept");
    }

    // the page reads the document by a path relative to its own, and is titled with the composition's name.
    [TestMethod]
    public async Task TheSwaggerPage_IsServed_WithTheDocument()
    {
        var program = Program(_ => ProgramInvocationResult.Completed(),
            ControllerDocument.Of(Greetings, "api", null, new ControllerDocument.Action("Hello", RDWebAnnotations.HttpGet, "hello")));
        await using var host = await CreateAsync(Returns(program), "--RDWeb:Composition", "NavalBattle.rdcomposition", "--RDWeb:OpenApi", "true");
        await using var app = await StartAsync(host);

        using var page = await app.Client.GetAsync($"{RDWebHostApplication.SwaggerPath.TrimStart('/')}/index.html", TestContext.CancellationToken);
        using var script = await app.Client.GetAsync($"{RDWebHostApplication.SwaggerPath.TrimStart('/')}/index.js", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, page.StatusCode);
        Assert.AreEqual("text/html", page.Content.Headers.ContentType?.MediaType);
        StringAssert.Contains(await page.Content.ReadAsStringAsync(TestContext.CancellationToken), "<title>NavalBattle</title>");
        StringAssert.Contains(await script.Content.ReadAsStringAsync(TestContext.CancellationToken), $"\"..{RDWebOpenApi.DocumentPath}\"");
    }

    // the RDWeb:OpenApi key decides it when it is given, and the environment when it is not: Development serves them, any other does not.
    [TestMethod]
    [DataRow("Development", null, true)]
    [DataRow("Production", null, false)]
    [DataRow("Staging", null, false)]
    [DataRow("Production", "true", true)]
    [DataRow("Development", "false", false)]
    public async Task TheDocumentAndItsSwaggerPage_AreServedInDevelopment_OrAsOpenApiSays(string environment, string? openApi, bool served)
    {
        var program = Program(_ => ProgramInvocationResult.Completed(),
            ControllerDocument.Of(Greetings, "api", null, new ControllerDocument.Action("Hello", RDWebAnnotations.HttpGet, "hello")));
        string[] args = openApi is null
            ? ["--RDWeb:Composition", "app.rdcomposition"]
            : ["--RDWeb:Composition", "app.rdcomposition", "--RDWeb:OpenApi", openApi];
        await using var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory, EnvironmentName = environment }, Returns(program),
            TestContext.CancellationToken, new InMemoryFileProvider());
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync(RDWebOpenApi.DocumentPath.TrimStart('/'), TestContext.CancellationToken);
        using var page = await app.Client.GetAsync($"{RDWebHostApplication.SwaggerPath.TrimStart('/')}/index.html", TestContext.CancellationToken);

        var expected = served ? HttpStatusCode.OK : HttpStatusCode.NotFound;
        Assert.AreEqual(expected, response.StatusCode, "the document");
        Assert.AreEqual(expected, page.StatusCode, "the page");
    }

    // the host's file is the one the provider holds, and it asks that provider to watch it: a source's setting is read, never a file watcher.
    [TestMethod]
    public async Task TheHostsOwnAppsettingsJson_IsReloadedWhenItChanges_AsTheApplicationsIs()
    {
        var files = new InMemoryFileProvider();
        await using var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production" }, NoLoad,
            TestContext.CancellationToken, files);

        var source = HostSource(host, files);

        Assert.IsTrue(source.ReloadOnChange, "the host's file reloads on change");
        Assert.IsTrue(source.Optional, "a host with no file of its own starts");
        Assert.Contains("appsettings.json", files.Watched, "the host's provider is the one watched");
    }

    // the host's own appsettings.json source, the one that reads the given provider.
    private static JsonConfigurationSource HostSource(RDWebHostApplication host, IFileProvider files)
        => ((IConfigurationBuilder)host.Application.Configuration).Sources.OfType<JsonConfigurationSource>()
            .Single(source => ReferenceEquals(source.FileProvider, files));

    // the host's settings are the first source, so that the application's own appsettings.json of the content root, and every source after it, win over it.
    [TestMethod]
    public async Task TheHostsOwnSettings_AreTheFirstSource_BeforeTheApplicationsOwnAppsettingsJson()
    {
        var files = new InMemoryFileProvider(new Dictionary<string, string> { ["appsettings.json"] = "{}" });
        await using var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production" }, NoLoad,
            TestContext.CancellationToken, files);

        var sources = ((IConfigurationBuilder)host.Application.Configuration).Sources;
        var others = sources.OfType<JsonConfigurationSource>().Where(source => !ReferenceEquals(source.FileProvider, files)).ToList();

        Assert.AreSame(HostSource(host, files), sources[0], "the host's file is the first source");
        Assert.IsNotEmpty(others, "the application's own appsettings.json is a source of the application");
        Assert.IsTrue(others.All(source => sources.IndexOf(source) > 0), "each of them comes after the host's");
    }

    // the given provider's file holds a key no real appsettings.json has, so only that provider can supply it (the content root's own file is a later source
    // and wins over a key both hold); a later source says otherwise: here the command line, which is the last one.
    [TestMethod]
    [DataRow(null, "FromTheHostsFile")]
    [DataRow("Critical", "Critical")]
    public async Task TheHostsOwnSettings_ApplyWhereverItIsStartedFrom_UnderTheCommandLine(string? commandLine, string expected)
    {
        const string key = "RDWebTests:HostSetting";
        var files = new InMemoryFileProvider(new Dictionary<string, string>
        {
            ["appsettings.json"] = $$"""{ "RDWebTests": { "HostSetting": "FromTheHostsFile" } }""",
        });

        await using var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = commandLine is null ? [] : [$"--{key}", commandLine], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production",
            },
            NoLoad, TestContext.CancellationToken, files);

        Assert.AreEqual(expected, host.Application.Configuration[key]);
    }

    [TestMethod]
    public async Task ThePoolsOptions_AreReadFromTheirSection()
    {
        var program = Program(_ => ProgramInvocationResult.Completed());

        await using var host = await CreateAsync(Returns(program),
            "--RDWeb:Composition", "app.rdcomposition", "--RDWeb:Pool:MinMachines", "2", "--RDWeb:Pool:MaxMachines", "2");

        Assert.HasCount(2, program.Made, "the pool starts with MinMachines machines; its default is 1");
    }

    // the RDWeb library's factory each application gives its program.
    private static RDWebLibraryFactory LibrariesOf(ComposedProgramOptions? options)
        => (RDWebLibraryFactory)options!.ExtensionLibraries!.Single(library => library.Library.Name == RDWebLibrary.Name).Factory;

    [TestMethod]
    public async Task TheHttpClientsOptions_AreReadFromTheirSection_AndEachApplicationHasAClientOfItsOwn()
    {
        ComposedProgramOptions? configured = null;
        ComposedProgramOptions? unconfigured = null;

        await using var withOptions = await CreateAsync((_, options, _) =>
            {
                configured = options;
                return Task.FromResult<IComposedProgram>(Program(_ => ProgramInvocationResult.Completed()));
            },
            "--RDWeb:Composition", "app.rdcomposition", "--RDWeb:Http:DefaultTimeoutMs", "2500",
            "--RDWeb:Http:Credentials:Stripe:Secret", "sk_test_host", "--RDWeb:Http:Credentials:Stripe:Hosts:0", "api.stripe.com");
        await using var withNone = await CreateAsync((_, options, _) =>
            {
                unconfigured = options;
                return Task.FromResult<IComposedProgram>(Program(_ => ProgramInvocationResult.Completed()));
            },
            "--RDWeb:Composition", "app.rdcomposition");

        var request = LibrariesOf(configured).Http.Create("POST", "https://api.stripe.com/v1/customers", "stripe", out _, out _);
        Assert.AreEqual((2500, "Stripe"), (request?.TimeoutMs, request?.Credential?.Name));
        Assert.IsNull(LibrariesOf(unconfigured).Http.Create("POST", "https://api.stripe.com/v1/customers", "Stripe", out var number, out _));
        Assert.AreEqual(5, number, "another application's credential is not this one's");
        Assert.AreNotSame(LibrariesOf(configured), LibrariesOf(unconfigured));
    }

    [TestMethod]
    public async Task ACredentialThatCannotBeSent_FailsTheHostsStart_WithoutItsSecret()
    {
        var exception = await Assert.ThrowsExactlyAsync<ArgumentException>(() => CreateAsync(Returns(Program(_ => ProgramInvocationResult.Completed())),
            "--RDWeb:Composition", "app.rdcomposition", "--RDWeb:Http:Credentials:Stripe:Secret", "sk_test_hostsecret"));

        StringAssert.Contains(exception.Message, "Stripe");
        Assert.DoesNotContain("sk_test_hostsecret", exception.Message);
    }

    private const string DatabasePassword = "pw_Secret7RecognisableZ";

    [TestMethod]
    public async Task TheDatabases_AreReadFromTheirSection_AndEachApplicationHasItsOwn()
    {
        ComposedProgramOptions? configured = null;
        ComposedProgramOptions? unconfigured = null;

        await using var withDatabase = await CreateAsync((_, options, _) =>
            {
                configured = options;
                return Task.FromResult<IComposedProgram>(Program(_ => ProgramInvocationResult.Completed()));
            },
            "--RDWeb:Composition", "app.rdcomposition", "--RDWeb:Data:site:Provider", "PostgreSQL",
            "--RDWeb:Data:site:ConnectionString", "Host=db.invalid");
        await using var withNone = await CreateAsync((_, options, _) =>
            {
                unconfigured = options;
                return Task.FromResult<IComposedProgram>(Program(_ => ProgramInvocationResult.Completed()));
            },
            "--RDWeb:Composition", "app.rdcomposition");

        Assert.IsNotNull(LibrariesOf(configured).Databases.Find("site", out var wrong), wrong);
        Assert.IsNull(LibrariesOf(unconfigured).Databases.Find("site", out _), "another application's database is not this one's");
    }

    [TestMethod]
    [DataRow("ConnectionString", "Host=db.invalid;Nonsense=pw_Secret7RecognisableZ", DisplayName = "a connection string that is not one")]
    [DataRow("MaxRows", "0", DisplayName = "no rows")]
    public async Task ADatabaseWithAWrongKey_FailsTheHostsStart_NamingIt_WithoutTheConnectionString(string key, string value)
    {
        var settings = new Dictionary<string, string>
        {
            ["Provider"] = "PostgreSQL",
            ["ConnectionString"] = $"Host=db.invalid;Password={DatabasePassword}",
            [key] = value,
        };

        var exception = await Assert.ThrowsExactlyAsync<ArgumentException>(() => CreateAsync(Returns(Program(_ => ProgramInvocationResult.Completed())),
            ["--RDWeb:Composition", "app.rdcomposition", .. settings.SelectMany(setting => new[] { $"--RDWeb:Data:site:{setting.Key}", setting.Value })]));

        Assert.Contains($"RDWeb:Data:site:{key}", exception.Message);
        Assert.DoesNotContain(DatabasePassword, exception.ToString());
    }

    // nothing connects to a database until a command runs: no server answers this one, and the host starts.
    [TestMethod]
    public async Task ADatabaseWhoseServerIsNotThere_DoesNotKeepTheHostFromStarting()
    {
        await using var host = await CreateAsync(Returns(Program(_ => ProgramInvocationResult.Completed())), "--RDWeb:Composition", "app.rdcomposition",
            "--RDWeb:Data:site:Provider", "PostgreSQL", "--RDWeb:Data:site:ConnectionString", "Host=db.invalid;Timeout=1");
        await using var app = await StartAsync(host);
    }

    // the database's warnings go to the application's log: its logger is made by the application's factory.
    [TestMethod]
    public async Task TheDatabases_LogToTheApplicationsLoggers()
    {
        var categories = new CategoryProvider();
        await using var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", "app.rdcomposition"], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production",
            },
            Returns(Program(_ => ProgramInvocationResult.Completed())), TestContext.CancellationToken, new InMemoryFileProvider(),
            builder => builder.Logging.AddProvider(categories));

        Assert.Contains("RDCore.Web.Runtime.Data.RDWebDatabases", categories.Made);
    }

    private sealed class CategoryProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Made { get; } = new();

        public ILogger CreateLogger(string categoryName)
        {
            Made.Enqueue(categoryName);
            return NullLogger.Instance;
        }

        public void Dispose()
        {
        }
    }

    // a program with no Program.Run and no service, one standard-module controller whose action takes no context: the host does not dispatch it.
    private static ScriptedProgram Undispatched(params string[] moduleAnnotations)
    {
        var document = ModuleDocument.Standard("OrdersController").Annotation(RDWebAnnotations.Controller, "api/orders");
        foreach (var annotation in moduleAnnotations)
        {
            document.Annotation(annotation);
        }

        document.Blank().Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long"));
        return Program(_ => ProgramInvocationResult.Returned(JsonValue.Create("order 7")), document.Build());
    }

    [TestMethod]
    public async Task AnUndispatchedProgramThatAsksForNoAuthentication_IsServed()
    {
        await using var host = await CreateAsync(Returns(Undispatched()), "--RDWeb:Composition", "app.rdcomposition");
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync("api/orders/7", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [TestMethod]
    public async Task AnUndispatchedProgramWhoseControllerHasAuthorize_IsAStartupError_AndMakesNoMachine()
    {
        var program = Undispatched(RDWebAnnotations.Authorize);

        var exception = await Assert.ThrowsExactlyAsync<RDWebStartupException>(
            () => CreateAsync(Returns(program), "--RDWeb:Composition", "app.rdcomposition"));

        StringAssert.Contains(exception.Message, "OrdersController");
        Assert.IsEmpty(program.Made, "nothing it protects is served: not even a machine is made");
    }

    // refused before Program.Run, which would take a machine.
    [TestMethod]
    public async Task AGetWithAParameterOfAClass_IsAStartupError_BeforeProgramRun_AndMakesNoMachine()
    {
        var entryPoint = ModuleDocument.Standard("Program").Sub("Run").Build();
        var controller = ModuleDocument.Standard("OrdersController").Annotation(RDWebAnnotations.Controller, "api/orders").Blank()
            .Member("List", MemberKind.Function, [(RDWebAnnotations.HttpGet, [])], new ModuleDocument.Parameter("filter", "Order")).Build();
        var root = new Uri("file:///c:/app/");
        var list = new VBFunctionMemberSymbol(root, root, "List", ScopeKind.Module, SymbolKindExt.Function, VBStringType.TypeInfo,
            new SourceRange(0, 0, 0, 1), new SourceRange(0, 0, 0, 1), AccessModifier.Public)
        {
            Parameters = [new VBParameterSymbol(root, root, "filter", new SourceRange(0, 0, 0, 1), new SourceRange(0, 0, 0, 1), ParameterKind.ExplicitByVal,
                VBClassType.FromClassModule(new VBClassModuleSymbol(root, root, "Order")), false)],
        };
        var program = new ScriptedProgram(() => new ScriptedMachine(_ => ProgramInvocationResult.Completed()), [entryPoint, controller])
        {
            Schemas = prefix => new ProgramJsonSchemas((_, _) => list, _ => null, prefix),
        };

        var exception = await Assert.ThrowsExactlyAsync<RDWebStartupException>(
            () => CreateAsync(Returns(program), "--RDWeb:Composition", "app.rdcomposition"));

        StringAssert.Contains(exception.Message, "RDW00010");
        Assert.IsEmpty(program.Made);
    }

    [TestMethod]
    public async Task AKeptMachinesEndpoint_IsServedByTheKeptMachines_WithTheOptionsOfTheirSection()
    {
        var program = Program(_ => ProgramInvocationResult.Completed(),
            ControllerDocument.Of(Games, "api/games/{game}", "game",
                new ControllerDocument.Action("NewGame", RDWebAnnotations.HttpPost, "new", NewMachine: true)));
        await using var host = await CreateAsync(Returns(program),
            "--RDWeb:Composition", "app.rdcomposition", "--RDWeb:Pool:MinMachines", "0", "--RDWeb:KeptMachines:MaxMachines", "1");
        await using var app = await StartAsync(host);

        using var first = await app.Client.PostAsync("api/games/g1/new", null, TestContext.CancellationToken);
        using var second = await app.Client.PostAsync("api/games/g2/new", null, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, second.StatusCode, "one kept machine at most: the second game finds none");
        Assert.HasCount(1, program.Made, "the pool made none, and the kept machines one");
    }
}
