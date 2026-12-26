using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RDCore.SDK.Model.AST;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using RDCore.Web.Machines;
using RDCore.Web.Tests.Hosting;
using System.Net;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The exception handler that <c>Program.Run</c> names: asked about a run-time error that no controller answered, in a run of its own, and the one log
/// line of that error. The host serves in memory, and the program's machines are the test's.
/// </summary>
[TestClass]
public sealed class RDWebExceptionHandlerTests
{
    // in the error's description, the request's path and one of its headers.
    private const string Mark = "7f3a-mark";

    private const string Handler = "Errors.AnswerTo";

    public TestContext TestContext { get; set; } = null!;

    private static ModuleDocument.Parameter P(string name, string type) => new(name, type);

    private static ProgramInvocationResult Error() => ProgramInvocationResult.RuntimeError(1004, $"description {Mark}", "VBR01004");

    // what ResponseOf makes of the Result, or of the Nothing, that the handler returned.
    private static ProgramInvocationResult Result(int status)
        => ProgramInvocationResult.Returned(new JsonObject { ["IsResult"] = true, ["StatusCode"] = status, ["Detail"] = "unavailable" });

    private static ProgramInvocationResult Nothing()
        => ProgramInvocationResult.Returned(new JsonObject { ["IsResult"] = false, ["StatusCode"] = 0 });

    // Program.Run, a filter, the handler, whose parameters have names of its own, and the controller given: api/orders/{id}, or api/games/{game}.
    private static ScriptedProgram Program(string controller, string? named, Func<ProgramInvocation, ProgramInvocationResult> action,
        Func<ProgramInvocation, ProgramInvocationResult> handler)
    {
        var recorded = new JsonObject
        {
            ["services"] = new JsonArray(),
            ["filters"] = new JsonArray("Filters.Audit"),
            ["authentication"] = new JsonArray(),
            ["policies"] = new JsonArray(),
            ["exceptionHandler"] = named ?? string.Empty,
        }.ToJsonString();
        var served = controller switch
        {
            "class" => ModuleDocument.Class("OrdersController").Predeclared().Annotation(RDWebAnnotations.Controller, "api/orders")
                .Function("Create")
                .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], P("id", "String")),
            "module" => ModuleDocument.Standard("Orders").Annotation(RDWebAnnotations.Controller, "api/orders")
                .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], P("id", "String")),
            _ => ModuleDocument.Standard("Games").Annotation(RDWebAnnotations.Controller, "api/games/{game}")
                .Annotation(RDWebAnnotations.KeptMachine, "game").Blank()
                .Member("Start", MemberKind.Function, [(RDWebAnnotations.NewMachine, []), (RDWebAnnotations.HttpPost, ["new"])])
                .Member("State", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["state"])]),
        };
        ModuleDocument[] modules =
        [
            ModuleDocument.Standard("Program").Sub("Run", new ModuleDocument.Parameter("builder", "WebApplicationBuilder", "RDWeb")),
            ModuleDocument.Standard("Filters").Function("Audit"),
            ModuleDocument.Standard("Errors").FunctionAs("AnswerTo", new ModuleDocument.Parameter("_", "Result", "RDWeb"), [],
                new ModuleDocument.Parameter("failed", "RequestContext", "RDWeb"), P("code", "Long"), P("why", "String")),
            served,
        ];
        return new ScriptedProgram(() => new ScriptedMachine(invocation => invocation switch
        {
            { Module: RDWebStartup.ProgramModule } => ProgramInvocationResult.Returned(JsonValue.Create(recorded)),
            { Module: "Errors" } => handler(invocation),
            _ => action(invocation),
        }), [.. modules.Select(module => module.Build())]);
    }

    // the runs of the handler.
    private static ProgramInvocation[] Asked(ScriptedProgram program)
        => [.. program.Made.SelectMany(machine => machine.Invocations).Where(invocation => invocation.Module == "Errors")];

    private async Task<RDWebHostApplication> StartAsync(ScriptedProgram program, RDWebFailureResponseTests.Recorder log, string environment = "Production")
    {
        var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", "app.rdcomposition"], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = environment,
            },
            (_, _, _) => Task.FromResult<IComposedProgram>(program), TestContext.CancellationToken, hostFiles: new InMemoryFileProvider(),
            configure: builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Logging.ClearProviders();
                builder.Logging.AddProvider(log);
                builder.Logging.AddFilter<RDWebFailureResponseTests.Recorder>(null, LogLevel.Trace);
            });
        await host.Application.StartAsync(TestContext.CancellationToken);
        return host;
    }

    private async Task<(HttpStatusCode Status, JsonNode? Body)> GetAsync(RDWebHostApplication host, string path)
    {
        using var client = host.Application.GetTestClient();
        using var message = new HttpRequestMessage(HttpMethod.Get, path);
        message.Headers.Add("X-Client", Mark);
        using var response = await client.SendAsync(message, TestContext.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);
        return (response.StatusCode, body.Length == 0 ? null : JsonNode.Parse(body));
    }

    [TestMethod]
    [DataRow("class")]
    [DataRow("module")]
    [DataRow("kept")]
    public async Task AnErrorNothingAnswered_IsAnsweredByTheFunction_GivenTheRequestTheNumberAndTheDescription(string controller)
    {
        var program = Program(controller, Handler, invocation => invocation.Procedure == "Start" ? Nothing() : Error() with { EndedProgram = controller == "kept" },
            _ => Result(503));
        await using var host = await StartAsync(program, new());
        var path = controller == "kept" ? "api/games/g1/state" : "api/orders/7";
        if (controller == "kept")
        {
            using var client = host.Application.GetTestClient();
            using var made = await client.PostAsync("api/games/g1/new", content: null, TestContext.CancellationToken);
            Assert.IsTrue(made.IsSuccessStatusCode, "the key's program is made");
        }

        var (status, body) = await GetAsync(host, path);

        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, status);
        Assert.AreEqual("unavailable", (string?)body!["detail"]);
        var asked = Asked(program).Single();
        Assert.AreEqual(Handler, $"{asked.Module}.{asked.Procedure}");
        var context = asked.Calls.Single();
        Assert.AreEqual("request RDWeb.Requests.ContextOf", $"{context.Name} {context.Module}.{context.Procedure}");
        var request = JsonNode.Parse(((ProgramValueArgument)context.Arguments.Single()).Value!.GetValue<string>())!;
        Assert.AreEqual($"/{path}", (string?)request["path"]);
        Assert.AreEqual(Mark, (string?)request["headers"]!["X-Client"]);
        Assert.HasCount(3, asked.ProcedureArguments);
        Assert.AreEqual("failed=request", $"{asked.ProcedureArguments[0].Parameter}={((ProgramCallArgument)asked.ProcedureArguments[0]).Call}");
        var number = (ProgramValueArgument)asked.ProcedureArguments[1];
        Assert.AreEqual("code=1004", $"{number.Parameter}={number.Value!.GetValue<int>()}");
        var description = (ProgramValueArgument)asked.ProcedureArguments[2];
        Assert.AreEqual($"why=description {Mark}", $"{description.Parameter}={description.Value!.GetValue<string>()}");
        Assert.IsEmpty(asked.Arguments);
        Assert.IsEmpty(asked.Guards);
        Assert.IsNull(asked.Factory);
        Assert.IsNull(asked.BeforeProcedure);
        Assert.IsNull(asked.OnError);
        Assert.AreEqual("RDWeb.Requests.ResponseOf", string.Join(",", asked.ResultCalls.Select(call => $"{call.Module}.{call.Procedure}")));
        if (controller == "kept")
        {
            var kept = program.Made.Single(machine => machine.Invocations.Any(invocation => invocation.Procedure == "State"));
            Assert.IsTrue(kept.Invocations.All(invocation => invocation.Module == "Games"), "the kept machine runs its controller alone");
            var (after, _) = await GetAsync(host, path);
            Assert.AreEqual(HttpStatusCode.NotFound, after, "the program that the error ended stays ended, whatever the function answers");
        }
    }

    [TestMethod]
    [DataRow(ExecutionOutcome.Completed, HttpStatusCode.Conflict)]
    [DataRow(ExecutionOutcome.Halted, HttpStatusCode.InternalServerError)]
    [DataRow(ExecutionOutcome.Interrupted, HttpStatusCode.InternalServerError)]
    [DataRow(ExecutionOutcome.NotFound, HttpStatusCode.InternalServerError)]
    [DataRow(ExecutionOutcome.NotImplemented, HttpStatusCode.InternalServerError)]
    // a run-time error that a refused argument of the request is.
    [DataRow(ExecutionOutcome.RuntimeError, HttpStatusCode.BadRequest)]
    public async Task WhateverIsNotAnUnansweredError_DoesNotAskTheFunction(ExecutionOutcome outcome, HttpStatusCode expected)
    {
        var program = Program("class", Handler,
            _ => outcome switch
            {
                ExecutionOutcome.Completed => Result(409),
                ExecutionOutcome.RuntimeError => Error() with { RefusedArgument = "id" },
                _ => ProgramInvocationResult.Ended(outcome, "why"),
            }, _ => Result(503));
        await using var host = await StartAsync(program, new());

        var (status, _) = await GetAsync(host, "api/orders/7");

        Assert.AreEqual(expected, status);
        Assert.IsEmpty(Asked(program));
    }

    [TestMethod]
    [DataRow("Nothing", "Development")]
    [DataRow("Nothing", "Production")]
    [DataRow("another error", "Development")]
    [DataRow("End", "Development")]
    [DataRow("the machine throws", "Development")]
    public async Task AFunctionThatGivesNoAnswer_LeavesTheErrorsOwn500_AndIsAskedOnce(string what, string environment)
    {
        var program = Program("class", Handler, _ => Error(), _ => what switch
        {
            "Nothing" => Nothing(),
            "another error" => ProgramInvocationResult.RuntimeError(5, "another", "VBR00005"),
            "End" => ProgramInvocationResult.Ended(ExecutionOutcome.Halted, "End"),
            _ => throw new InvalidOperationException("thrown"),
        });
        await using var host = await StartAsync(program, new(), environment);

        var (status, body) = await GetAsync(host, "api/orders/7");

        Assert.AreEqual(HttpStatusCode.InternalServerError, status);
        if (environment == "Development")
        {
            Assert.AreEqual(1004, (int?)body!["errorNumber"], "the first error's");
            Assert.AreEqual($"description {Mark}", (string?)body["detail"]);
        }
        else
        {
            Assert.IsNull(body!["errorNumber"]);
            Assert.IsNull(body["detail"]);
        }

        Assert.HasCount(1, Asked(program));
    }

    [TestMethod]
    public async Task AProgramThatNamesNoFunction_AnswersAsItDid_AndLogsAsItDid()
    {
        var program = Program("class", named: null, _ => Error(), _ => Result(503));
        var log = new RDWebFailureResponseTests.Recorder();
        await using var host = await StartAsync(program, log, "Development");

        var (status, body) = await GetAsync(host, "api/orders/7");

        Assert.AreEqual(HttpStatusCode.InternalServerError, status);
        Assert.AreEqual(1004, (int?)body!["errorNumber"]);
        Assert.IsEmpty(Asked(program));
        var line = Assert.ContainsSingle(log.OfRDWeb);
        Assert.AreEqual("OrdersController.GetOrder answered 500: RuntimeError, error 1004.", line.Message);
    }

    [TestMethod]
    [DataRow("answered", LogLevel.Warning, "answered 503 by Errors.AnswerTo.")]
    [DataRow("Nothing", LogLevel.Error, "not answered by Errors.AnswerTo.")]
    [DataRow("another error", LogLevel.Error, "; Errors.AnswerTo did not complete: RuntimeError, error 5.")]
    [DataRow("the machine throws", LogLevel.Error, "; Errors.AnswerTo did not complete: System.InvalidOperationException.")]
    public async Task EachError_IsLoggedOnce_WithItsNumber_AndNoneOfItsText(string what, LogLevel level, string ending)
    {
        var program = Program("class", Handler, _ => Error(), _ => what switch
        {
            "answered" => Result(503),
            "Nothing" => Nothing(),
            "another error" => ProgramInvocationResult.RuntimeError(5, Mark, "VBR00005"),
            _ => throw new InvalidOperationException(Mark),
        });
        var log = new RDWebFailureResponseTests.Recorder();
        await using var host = await StartAsync(program, log);

        await GetAsync(host, $"api/orders/{Mark}");

        var line = Assert.ContainsSingle(log.OfRDWeb);
        Assert.AreEqual(level, line.Level);
        StringAssert.StartsWith(line.Message, "OrdersController.GetOrder: run-time error 1004 (VBR01004)");
        StringAssert.EndsWith(line.Message, ending);
        Assert.DoesNotContain(Mark, line.Message);
        Assert.IsNull(line.Exception);
    }

    // the visitor leaves while the action runs, which then raises its error.
    [TestMethod]
    public async Task ARequestTheClientLeft_DoesNotAskTheFunction()
    {
        using var visitor = new CancellationTokenSource();
        var program = Program("module", Handler, _ =>
        {
            visitor.Cancel();
            return Error();
        }, _ => Result(503));
        var planner = RDWebDispatchPlanner.Create(RDWebProgramModules.Of(program),
            RDWebApplicationConfiguration.Empty with { ExceptionHandler = Handler }, [], []);
        var endpoint = RDWebEndpointReader.Read(program).Single();
        await using var pool = await RDWebMachinePool.StartAsync(program, new() { MinMachines = 1, MaxMachines = 1 }, TestContext.CancellationToken);
        var log = new RDWebFailureResponseTests.Recorder();
        var builder = WebApplication.CreateEmptyBuilder(new() { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Logging.AddProvider(log);
        await using var app = builder.Build();
        var context = new DefaultHttpContext { RequestServices = app.Services, RequestAborted = visitor.Token };
        context.Response.Body = new MemoryStream();
        context.Request.Method = "GET";
        context.Request.Path = "/api/orders/7";
        context.Request.RouteValues["id"] = "7";

        await RDWebRequests.ServeAsync(context, endpoint, pool, keptMachines: null, planner.PlanOf(endpoint));

        Assert.IsEmpty(Asked(program));
        var line = Assert.ContainsSingle(log.OfRDWeb);
        Assert.AreEqual("Orders.GetOrder answered 500: RuntimeError, error 1004.", line.Message);
    }

    // the visitor leaves while the function runs, which ends as the pool ends a run that was cancelled.
    [TestMethod]
    [DataRow("interrupted")]
    [DataRow("cancelled")]
    public async Task ARequestTheClientLeftWhileTheFunctionRan_IsLoggedAsWithoutAFunction(string how)
    {
        using var visitor = new CancellationTokenSource();
        var program = Program("module", Handler, _ => Error(), _ =>
        {
            visitor.Cancel();
            return how == "interrupted"
                ? ProgramInvocationResult.Ended(ExecutionOutcome.Interrupted, "why")
                : throw new OperationCanceledException(visitor.Token);
        });
        var planner = RDWebDispatchPlanner.Create(RDWebProgramModules.Of(program),
            RDWebApplicationConfiguration.Empty with { ExceptionHandler = Handler }, [], []);
        var endpoint = RDWebEndpointReader.Read(program).Single();
        await using var pool = await RDWebMachinePool.StartAsync(program, new() { MinMachines = 1, MaxMachines = 1 }, TestContext.CancellationToken);
        var log = new RDWebFailureResponseTests.Recorder();
        var builder = WebApplication.CreateEmptyBuilder(new() { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Logging.AddProvider(log);
        await using var app = builder.Build();
        var context = new DefaultHttpContext { RequestServices = app.Services, RequestAborted = visitor.Token };
        context.Response.Body = new MemoryStream();
        context.Request.Method = "GET";
        context.Request.Path = "/api/orders/7";
        context.Request.RouteValues["id"] = "7";

        await RDWebRequests.ServeAsync(context, endpoint, pool, keptMachines: null, planner.PlanOf(endpoint));

        Assert.HasCount(1, Asked(program));
        var line = Assert.ContainsSingle(log.OfRDWeb);
        Assert.AreEqual("Orders.GetOrder answered 500: RuntimeError, error 1004.", line.Message);
    }
}
