using Microsoft.AspNetCore.Builder;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using RDCore.Web.Tests.Hosting;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The host's start of a program served with RDWeb's dispatch, and each request's run: <c>Program.Run</c> once, on a machine of its own, then one run per
/// request of the request's context, the services, the filters, the controller's factory and hooks, the action, and <c>RDWeb.Requests.ResponseOf</c>. The
/// program's machines are the test's: they answer as the RDWeb library and the program would, and keep what they were asked to run.
/// </summary>
[TestClass]
public sealed class RDWebHostDispatchTests
{
    public TestContext TestContext { get; set; } = null!;

    // a parameter declared As type.
    private static ModuleDocument.Parameter P(string name, string type) => new(name, type);

    // what Program.Run recorded, as RDWeb.Startup.Recorded returns it, the text of its JSON: the registrations given, and the filters.
    private static JsonNode Recorded(IEnumerable<(string Name, string Lifetime, string Factory)>? services = null, string[]? filters = null,
        string[]? authentication = null)
        => JsonValue.Create(new JsonObject
        {
            ["services"] = new JsonArray([.. (services ?? []).Select(service
                => (JsonNode)new JsonObject { ["name"] = service.Name, ["lifetime"] = service.Lifetime, ["factory"] = service.Factory })]),
            ["filters"] = new JsonArray([.. (filters ?? []).Select(filter => (JsonNode)JsonValue.Create(filter))]),
            ["authentication"] = new JsonArray([.. (authentication ?? []).Select(name
                => (JsonNode)new JsonObject { ["scheme"] = "OpenIdConnect", ["name"] = name })]),
            ["policies"] = new JsonArray(),
        }.ToJsonString());

    // the JSON text a value argument of a call is given: the request ContextOf reads, or the configuration CreateBuilder reads.
    private static JsonObject TextOf(ProgramArgument argument) => JsonNode.Parse(((ProgramValueArgument)argument).Value!.GetValue<string>())!.AsObject();

    // ResponseOf's reading of a value that is not a result: an RDWeb.Response, as JSON by its members.
    private static ProgramInvocationResult Body(JsonNode? body) => ProgramInvocationResult.Returned(new JsonObject { ["IsResult"] = false, ["Body"] = body });

    // a program of the modules, whose machines answer Program.Run with recorded (a failure when it is a result already), and each request with answer.
    private static ScriptedProgram Program(Func<ProgramInvocation, ProgramInvocationResult> answer, object? recorded, params ModuleDocument[] modules)
        => new(() => new ScriptedMachine(invocation => invocation is { Module: RDWebStartup.ProgramModule, Procedure: RDWebStartup.RunProcedure }
            ? recorded as ProgramInvocationResult ?? ProgramInvocationResult.Returned((JsonNode?)recorded)
            : answer(invocation)), [.. modules.Select(module => module.Build())]);

    private Task<RDWebHostApplication> CreateAsync(ScriptedProgram program, params string[] args)
        => RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", "app.rdcomposition", .. args], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production",
            },
            (_, _, _) => Task.FromResult<IComposedProgram>(program), TestContext.CancellationToken);

    private Task<RunningApplication> StartAsync(RDWebHostApplication host)
    {
        host.Application.Urls.Add("http://127.0.0.1:0");
        return RunningApplication.StartAsync(host.Application, _ => { }, TestContext.CancellationToken);
    }

    // Program.Run, given the builder, as the template writes it.
    private static ModuleDocument EntryPoint()
        => ModuleDocument.Standard("Program").Sub("Run", new ModuleDocument.Parameter("builder", "WebApplicationBuilder", "RDWeb"));

    // a controller with a default instance, made by its Create, whose GetOrder(id) serves GET /api/orders/{id}.
    private static ModuleDocument OrdersController(params ModuleDocument.Parameter[] factoryParameters)
        => ModuleDocument.Class("OrdersController").Predeclared().Annotation(RDWebAnnotations.Controller, "api/orders")
            .Function("Create", factoryParameters)
            .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long"));

    private static ProgramInvocation RequestRun(ScriptedProgram program)
        => program.Made.SelectMany(machine => machine.Invocations).Single(invocation => invocation.Module != RDWebStartup.ProgramModule);

    [TestMethod]
    public async Task ProgramRun_RunsOnceAtStartup_OnAMachineOfItsOwn_GivenTheBuilderTheLibraryMakesFromTheHostsConfiguration()
    {
        var program = Program(_ => Body(null), Recorded(), EntryPoint(), OrdersController());

        await using var host = await CreateAsync(program, "--App:Name", "Orders");

        var startup = program[0].Invocations.Single();
        Assert.AreEqual("Program.Run", $"{startup.Module}.{startup.Procedure}");
        var builder = startup.Calls.Single();
        Assert.AreEqual("builder RDWeb.Startup.CreateBuilder", $"{builder.Name} {builder.Module}.{builder.Procedure}");
        var configuration = TextOf(builder.Arguments.Single());
        Assert.AreEqual("Orders", configuration["App:Name"]?.GetValue<string>());
        Assert.AreEqual("builder", ((ProgramCallArgument)startup.ProcedureArguments.Single()).Call, "Run's own parameter is given the builder");
        var recorded = startup.ResultCalls.Single();
        Assert.AreEqual("RDWeb.Startup.Recorded", $"{recorded.Module}.{recorded.Procedure}");
        Assert.IsTrue(program[0].IsDisposed, "Program.Run's machine is disposed once it has run");
        Assert.IsTrue(program.Made.Skip(1).All(machine => machine.Invocations.IsEmpty), "the pool's machines run nothing at startup");
    }

    // every source of the host's configuration, each with a value under App and one that is not: RD-VBA code is given exactly the first ones. The variables'
    // names are the test's own, and they are set only while the host is made.
    [TestMethod]
    public async Task ProgramRun_IsGivenTheValuesUnderApp_AndNoOther_WhateverTheirSource()
    {
        var id = Guid.NewGuid().ToString("N");
        (string Name, string Value)[] variables =
        [
            ($"App__Env{id}", "named"), ($"SECRET_{id}", "no"), ($"APPLICATION__{id}", "no"), ($"RDWeb__App__{id}", "no"), ($"SQLCONNSTR_{id}", "no"),
        ];
        var folder = Directory.CreateTempSubdirectory("rdweb-app-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "appsettings.json"),
                """{ "App": { "Name": "Orders", "Hosts": [ "a", "b" ] }, "ConnectionStrings": { "Main": "no" }, "AppSecret": "no" }""",
                TestContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "appsettings.Production.json"),
                """{ "App": { "Page": { "Size": 20 } }, "RDWeb": { "Pool": { "MaxMachines": 1 } } }""", TestContext.CancellationToken);
            foreach (var (name, value) in variables)
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            var program = Program(_ => Body(null), Recorded(), EntryPoint(), OrdersController());
            await using var host = await RDWebHostApplication.CreateAsync(
                new WebApplicationOptions
                {
                    Args = ["--RDWeb:Composition", "app.rdcomposition", "--app:Port", "80", "--App", "no", "--Token", "no"],
                    ContentRootPath = folder.FullName,
                    EnvironmentName = "Production",
                },
                (_, _, _) => Task.FromResult<IComposedProgram>(program), TestContext.CancellationToken);

            Assert.AreEqual("no", host.Application.Configuration[$"ConnectionStrings:{id}"], "premise: the host has the values that are not given");
            var given = TextOf(program[0].Invocations.Single().Calls.Single().Arguments.Single());
            CollectionAssert.AreEquivalent(
                new[] { "app:name=Orders", "app:hosts:0=a", "app:hosts:1=b", "app:page:size=20", $"app:env{id}=named", "app:port=80" },
                given.Select(pair => $"{pair.Key.ToLowerInvariant()}={pair.Value}").ToArray());
        }
        finally
        {
            foreach (var (name, _) in variables)
            {
                Environment.SetEnvironmentVariable(name, null);
            }

            folder.Delete(recursive: true);
        }
    }

    [TestMethod]
    public async Task ARequest_IsOneRun_OfItsContext_TheServicesItsFactoryTakes_TheFactory_TheHooks_TheAction_AndResponseOf()
    {
        var program = Program(_ => Body(JsonValue.Create("order 7")),
            Recorded([("IClock", "Singleton", "Services.MakeClock"), ("IOrders", "Scoped", "Services.MakeOrders")]),
            EntryPoint(),
            ModuleDocument.Standard("Services").Function("MakeClock").Function("MakeOrders", new ModuleDocument.Parameter("clock", "IClock")),
            OrdersController(new ModuleDocument.Parameter("orders", "IOrders"), new ModuleDocument.Parameter("context", "RequestContext", "RDWeb")));
        await using var host = await CreateAsync(program);
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync("api/orders/7", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("\"order 7\"", await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
        var run = RequestRun(program);
        Assert.AreEqual("OrdersController.GetOrder", $"{run.Module}.{run.Procedure}");
        Assert.AreEqual("7", run.Arguments["id"]?.GetValue<string>());
        CollectionAssert.AreEqual(
            new[] { "request RDWeb.Requests.ContextOf", "singleton:IClock Services.MakeClock held", "scoped:IOrders Services.MakeOrders" },
            run.Calls.Select(call => $"{call.Name} {call.Module}.{call.Procedure}{(call.MachineHeld ? " held" : "")}").ToArray(),
            "each service is made after the ones it takes, and the singleton is the machine's");
        Assert.AreEqual("singleton:IClock", ((ProgramCallArgument)run.Calls[2].Arguments.Single()).Call);
        Assert.AreEqual("Create", run.Factory?.Procedure);
        CollectionAssert.AreEqual(new[] { "orders=scoped:IOrders", "context=request" },
            run.Factory!.Arguments.Cast<ProgramCallArgument>().Select(argument => $"{argument.Parameter}={argument.Call}").ToArray());
        Assert.AreEqual("RDWeb.IRequestHook.OnRequest", $"{run.BeforeProcedure?.Interface}.{run.BeforeProcedure?.Member}");
        Assert.AreEqual("RDWeb.IErrorHook.OnError", $"{run.OnError?.Interface}.{run.OnError?.Member}");
        var result = run.ResultCalls.Single();
        Assert.AreEqual("RDWeb.Requests.ResponseOf", $"{result.Module}.{result.Procedure}");
        Assert.IsInstanceOfType<ProgramResultArgument>(result.Arguments.Single());
    }

    [TestMethod]
    public async Task TheRequestsContext_IsMadeFromItsMethodPathAndHeaders_AndAnActionsRequestContextParameterIsGivenIt_NotTheQueryString()
    {
        var program = Program(_ => Body(null), Recorded(), EntryPoint(),
            ModuleDocument.Standard("Greetings").Annotation(RDWebAnnotations.Controller, "api").Member("Hello", MemberKind.Function,
                [(RDWebAnnotations.HttpGet, ["hello"])], new ModuleDocument.Parameter("request", "RequestContext", "RDWeb"),
                new ModuleDocument.Parameter("name", "String")));
        await using var host = await CreateAsync(program);
        await using var app = await StartAsync(host);
        using var message = new HttpRequestMessage(HttpMethod.Get, "api/hello?name=Ada&request=nope");
        message.Headers.Add("X-Client", "tests");

        using var response = await app.Client.SendAsync(message, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var run = RequestRun(program);
        CollectionAssert.AreEqual(new[] { "name" }, run.Arguments.Keys.ToArray(), "the query string binds the other parameters only");
        Assert.AreEqual("request=request", run.ProcedureArguments.Cast<ProgramCallArgument>().Select(argument => $"{argument.Parameter}={argument.Call}")
            .Single());
        var request = TextOf(run.Calls[0].Arguments.Single());
        Assert.AreEqual("GET /api/hello", $"{request["method"]} {request["path"]}");
        Assert.AreEqual("tests", request["headers"]!["X-Client"]?.GetValue<string>());
        Assert.IsFalse(request["user"]!["isAuthenticated"]!.GetValue<bool>());
        Assert.IsNull(run.Factory, "a standard module has no factory");
        Assert.IsNull(run.BeforeProcedure, "nor hooks");
    }

    [TestMethod]
    public async Task EachFilter_IsAGuard_InTheOrderProgramRunAddedIt_GivenTheServicesItTakes()
    {
        var program = Program(_ => Body(null), Recorded(filters: ["Filters.Audit", "Filters.Limit"]), EntryPoint(),
            ModuleDocument.Standard("Filters").Function("Audit", new ModuleDocument.Parameter("request", "RequestContext", "RDWeb")).Function("Limit"),
            OrdersController());
        await using var host = await CreateAsync(program);
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync("api/orders/1", TestContext.CancellationToken);

        var run = RequestRun(program);
        CollectionAssert.AreEqual(new[] { "Filters.Audit", "Filters.Limit" }, run.Guards.Select(guard => $"{guard.Module}.{guard.Procedure}").ToArray());
        Assert.AreEqual("request", ((ProgramCallArgument)run.Guards[0].Arguments.Single()).Call);
    }

    [TestMethod]
    public async Task AServiceTwoParametersTake_IsMadeOnce_WhenScoped_AndOnceForEach_WhenTransient()
    {
        var program = Program(_ => Body(null), Recorded([("IOrders", "Scoped", "Services.MakeOrders"), ("IClock", "Transient", "Services.MakeClock")]),
            EntryPoint(), ModuleDocument.Standard("Services").Function("MakeOrders").Function("MakeClock"),
            OrdersController(P("a", "IOrders"), P("b", "IOrders"), P("c", "IClock"), P("d", "IClock")));
        await using var host = await CreateAsync(program);
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync("api/orders/1", TestContext.CancellationToken);

        CollectionAssert.AreEqual(new[] { "request", "scoped:IOrders", "transient:IClock:0", "transient:IClock:1" },
            RequestRun(program).Calls.Select(call => call.Name).ToArray());
    }

    [TestMethod]
    public async Task AServiceClass_IsMadeByItsCreate_OnItsDefaultInstance_OrByNew_AndARegistrationOfItsNameWins()
    {
        var program = Program(_ => Body(null), Recorded([("Clock", "Scoped", "Services.MakeClock")]), EntryPoint(),
            ModuleDocument.Standard("Services").Function("MakeClock"),
            ModuleDocument.Class("Clock").Annotation(RDWebAnnotations.Service),
            ModuleDocument.Class("SqlOrders").Predeclared().Annotation(RDWebAnnotations.Service, "IOrders", "Singleton").Implements("IOrders")
                .Function("Create"),
            ModuleDocument.Class("Audit").Annotation(RDWebAnnotations.Service),
            OrdersController(P("orders", "IOrders"), P("clock", "Clock"), P("audit", "Audit")));
        await using var host = await CreateAsync(program);
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync("api/orders/1", TestContext.CancellationToken);

        CollectionAssert.AreEqual(new[] { "request", "singleton:IOrders SqlOrders.Create", "scoped:Clock Services.MakeClock", "scoped:Audit Audit.(New)" },
            RequestRun(program).Calls.Select(call => $"{call.Name}{(call.Name == "request" ? "" : $" {call.Module}.{call.Procedure ?? "(New)"}")}")
                .ToArray());
    }

    [TestMethod]
    [DataRow("""{ "IsResult": true, "StatusCode": 404, "Location": "", "Detail": "", "Body": null }""", 404, null, null, DisplayName = "NotFound")]
    [DataRow("""{ "IsResult": true, "StatusCode": 201, "Location": "/api/orders/8", "Detail": "", "Body": { "id": 8 } }""", 201, "/api/orders/8",
        """{"id":8}""", DisplayName = "Created")]
    [DataRow("""{ "IsResult": true, "StatusCode": 302, "Location": "/login", "Detail": "", "Body": null }""", 302, "/login", "", DisplayName = "Redirect")]
    [DataRow("""{ "IsResult": true, "StatusCode": 204, "Location": "", "Detail": "", "Body": null }""", 204, null, "", DisplayName = "NoContent")]
    [DataRow("""{ "IsResult": false, "StatusCode": 0, "Location": "", "Detail": "", "Body": { "id": 7 } }""", 200, null, """{"id":7}""",
        DisplayName = "a value")]
    [DataRow("""{ "IsResult": false, "StatusCode": 0, "Location": "", "Detail": "", "Body": null }""", 200, null, "null", DisplayName = "Empty")]
    public async Task WhatResponseOfReturns_IsTheResponse(string responseOf, int status, string? location, string? body)
    {
        var program = Program(_ => ProgramInvocationResult.Returned(JsonNode.Parse(responseOf)), Recorded(), EntryPoint(), OrdersController());
        await using var host = await CreateAsync(program);
        await using var app = await StartAsync(host);
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = app.Client.BaseAddress };

        using var response = await client.GetAsync("api/orders/7", TestContext.CancellationToken);

        Assert.AreEqual(status, (int)response.StatusCode);
        Assert.AreEqual(location, response.Headers.Location?.OriginalString);
        var content = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);
        if (body is null)
        {
            Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType, "a 4xx result with no body is a problem");
        }
        else
        {
            Assert.AreEqual(body, content);
        }
    }

    [TestMethod]
    public async Task ASubsValueThatIsNoResult_IsAnswered204()
    {
        var program = Program(_ => Body(null), Recorded(), EntryPoint(),
            ModuleDocument.Standard("Orders").Annotation(RDWebAnnotations.Controller, "api").Member("Touch", MemberKind.Procedure,
                [(RDWebAnnotations.HttpPost, ["touch"])]));
        await using var host = await CreateAsync(program);
        await using var app = await StartAsync(host);

        using var response = await app.Client.PostAsync("api/touch", null, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
    }

    // a controller class whose Act(id, order) serves api/orders/{id} for one verb. A request that can carry a body sends one; the order is that body
    // where the verb binds it, and is given nothing where it does not.
    [TestMethod]
    [DataRow(RDWebAnnotations.HttpGet, "GET", false, false)]
    [DataRow(RDWebAnnotations.HttpPost, "POST", false, true)]
    [DataRow(RDWebAnnotations.HttpPut, "PUT", false, true)]
    [DataRow(RDWebAnnotations.HttpPatch, "PATCH", false, true)]
    [DataRow(RDWebAnnotations.HttpDelete, "DELETE", false, false)]
    [DataRow(RDWebAnnotations.HttpDelete, "DELETE", true, true)]
    [DataRow(RDWebAnnotations.HttpHead, "HEAD", false, false)]
    [DataRow(RDWebAnnotations.HttpOptions, "OPTIONS", false, false)]
    public async Task ARequestOfEachVerb_RunsTheControllersActionOfItsAnnotation_WithTheBodyItBinds_AndItsValueIsTheResponse(string annotation,
        string method, bool fromBody, bool bindsBody)
    {
        (string, string[])[] annotations = fromBody ? [(annotation, ["{id}"]), (RDWebAnnotations.FromBody, ["order"])] : [(annotation, ["{id}"])];
        var program = Program(_ => Body(JsonValue.Create("done")), Recorded(), EntryPoint(),
            ModuleDocument.Class("OrdersController").Predeclared().Annotation(RDWebAnnotations.Controller, "api/orders").Function("Create")
                .Member("Act", MemberKind.Function, annotations, P("id", "Long"), P("order", "Variant")));
        await using var host = await CreateAsync(program);
        await using var app = await StartAsync(host);
        using var message = new HttpRequestMessage(new HttpMethod(method), "api/orders/7");
        if (method is "POST" or "PUT" or "PATCH" or "DELETE")
        {
            message.Content = new StringContent("""{ "item": "duck" }""", Encoding.UTF8, "application/json");
        }

        using var response = await app.Client.SendAsync(message, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(method == "HEAD" ? string.Empty : "\"done\"", await response.Content.ReadAsStringAsync(TestContext.CancellationToken),
            "the action's value is the response's body, which a HEAD leaves out");
        var run = RequestRun(program);
        Assert.AreEqual("OrdersController.Act", $"{run.Module}.{run.Procedure}");
        Assert.AreEqual("7", run.Arguments["id"]?.GetValue<string>());
        if (bindsBody)
        {
            Assert.AreEqual("duck", (string?)run.Arguments["order"]?["item"]);
        }
        else
        {
            Assert.IsFalse(run.Arguments.ContainsKey("order"), "the verb binds no body here");
        }
    }

    [TestMethod]
    public async Task AProgramWithNoEntryPointServiceOrFactory_IsServedAsEachProceduresRunAlone()
    {
        var program = Program(_ => ProgramInvocationResult.Returned(JsonValue.Create("Hello!")), Recorded(),
            ModuleDocument.Standard("Greetings").Annotation(RDWebAnnotations.Controller, "api").Member("Hello", MemberKind.Function,
                [(RDWebAnnotations.HttpGet, ["hello"])]));
        await using var host = await CreateAsync(program);
        await using var app = await StartAsync(host);

        using var response = await app.Client.GetAsync("api/hello", TestContext.CancellationToken);

        Assert.AreEqual("\"Hello!\"", await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
        var run = RequestRun(program);
        Assert.IsEmpty(run.Calls);
        Assert.IsEmpty(run.ResultCalls);
    }

    [TestMethod]
    public async Task AProgramRunThatDoesNotComplete_IsAStartupError_AndThePoolMakesNoMachine()
    {
        var program = Program(_ => Body(null), ProgramInvocationResult.RuntimeError(91, "Object variable not set", "VBR00091"), EntryPoint(),
            OrdersController());

        var exception = await Assert.ThrowsExactlyAsync<RDWebStartupException>(() => CreateAsync(program));

        StringAssert.Contains(exception.Message, "91");
        Assert.HasCount(1, program.Made, "only Program.Run's machine was made");
    }

    // each program the host refuses at startup, and a token its message names.
    [TestMethod]
    [DataRow("no service", "IOrders")]
    [DataRow("cycle", "IA -> IB -> IA")]
    [DataRow("singleton takes scoped", "IB")]
    [DataRow("not an object", "count")]
    [DataRow("no factory", "OrdersController.Create")]
    [DataRow("no filter", "Filters.Nope")]
    [DataRow("authentication", "Default")]
    [DataRow("authorize", "OrdersController")]
    public async Task AProgramTheDispatchCannotServe_IsAStartupError_NamingWhy(string why, string named)
    {
        var program = why switch
        {
            "no service" => Program(_ => Body(null), Recorded(), EntryPoint(), OrdersController(P("orders", "IOrders"))),
            "cycle" => Program(_ => Body(null), Recorded([("IA", "Scoped", "Services.MakeA"), ("IB", "Scoped", "Services.MakeB")]), EntryPoint(),
                ModuleDocument.Standard("Services").Function("MakeA", new ModuleDocument.Parameter("b", "IB"))
                    .Function("MakeB", new ModuleDocument.Parameter("a", "IA")),
                OrdersController(P("a", "IA"))),
            "singleton takes scoped" => Program(_ => Body(null),
                Recorded([("IA", "Singleton", "Services.MakeA"), ("IB", "Scoped", "Services.MakeB")]), EntryPoint(),
                ModuleDocument.Standard("Services").Function("MakeA", new ModuleDocument.Parameter("b", "IB")).Function("MakeB"),
                OrdersController(P("a", "IA"))),
            "not an object" => Program(_ => Body(null), Recorded(), EntryPoint(), OrdersController(P("count", "Long"))),
            "no factory" => Program(_ => Body(null), Recorded(), EntryPoint(),
                ModuleDocument.Class("OrdersController").Predeclared().Annotation(RDWebAnnotations.Controller, "api/orders")
                    .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long"))),
            "no filter" => Program(_ => Body(null), Recorded(filters: ["Filters.Nope"]), EntryPoint(), OrdersController()),
            "authentication" => Program(_ => Body(null), Recorded(authentication: ["Default"]), EntryPoint(), OrdersController()),
            _ => Program(_ => Body(null), Recorded(), EntryPoint(),
                ModuleDocument.Class("OrdersController").Predeclared().Annotation(RDWebAnnotations.Controller, "api/orders")
                    .Annotation(RDWebAnnotations.Authorize).Function("Create")
                    .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long"))),
        };

        var exception = await Assert.ThrowsExactlyAsync<RDWebStartupException>(() => CreateAsync(program));

        StringAssert.Contains(exception.Message, named);
        Assert.IsTrue(program.Made.All(machine => machine.Invocations.All(invocation => invocation.Module == RDWebStartup.ProgramModule)),
            "no request ran");

        // the endpoints are read before Program.Run runs, so a controller that asks for authorization is refused before any machine is made.
        Assert.HasCount(why == "authorize" ? 0 : 1, program.Made, "the pool made no machine");
    }
}
