using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using RDCore.Runtime.Hosting;
using RDCore.SDK.Runtime;
using RDCore.Web.Host;
using RDCore.Web.Tests.Hosting;
using System.Net;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The <c>HttpClient</c> module in a program RDCore runs: the composition <c>rdc compose</c> wrote from <c>Samples/RDWebHttp</c>, served by the host, whose
/// actions call a second server on the loopback address, under each mode of the execution policy's <c>Network</c> category. An integration test, in the
/// Slow category: both servers listen on real sockets.
/// </summary>
[TestClass]
[TestCategory("Slow")]
public sealed class RDWebHttpClientEndToEndTests
{
    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebHttp.rdcomposition");

    public TestContext TestContext { get; set; } = null!;

    // the host serving the composition, its machines under a policy whose Network rule is the mode given.
    private async Task<(RDWebHostApplication Host, RunningApplication App)> ServeAsync(ExecutionPolicyMode network, params string[] args)
    {
        var policy = new ExecutionPolicy { Network = new ExecutionRule(network) };
        var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", Composition, .. args], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Development",
            },
            (path, options, token) => ComposedProgramFile.LoadAsync(path, options with { Policy = policy }, token),
            TestContext.CancellationToken, new InMemoryFileProvider());
        host.Application.Urls.Add("http://127.0.0.1:0");
        return (host, await RunningApplication.StartAsync(host.Application, _ => { }, TestContext.CancellationToken));
    }

    // the server the program calls: it greets the caller its header names.
    private Task<RunningApplication> TargetAsync()
        => RunningApplication.StartAsync(app => app.MapGet("/hello", (HttpRequest request) => Results.Text($"hello {request.Headers["X-Caller"]}")),
            TestContext.CancellationToken);

    private async Task<(HttpStatusCode Status, string Body)> GetAsync(RunningApplication app, string action, Uri url)
    {
        using var response = await app.Client.GetAsync($"api/outbound/{action}?url={Uri.EscapeDataString(url.AbsoluteUri)}", TestContext.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    [TestMethod]
    public async Task UnderAllow_AProgramSendsARequest_AndAFailedExchangeIsAnHttpErrorFromRDWeb()
    {
        var (host, app) = await ServeAsync(ExecutionPolicyMode.Allow);
        await using var _ = host;
        await using var __ = app;
        Uri target;
        await using (var server = await TargetAsync())
        {
            target = new Uri(server.Client.BaseAddress!, "/hello");

            Assert.AreEqual((HttpStatusCode.OK, "\"200 hello RDWebHttp\""), await GetAsync(app, "fetch", target));
        }

        Assert.AreEqual((HttpStatusCode.OK, "\"-2147012867 RDWeb\""), await GetAsync(app, "trapped", target), "httpCannotConnect, a closed port");
    }

    [TestMethod]
    public async Task UnderBlock_Send_IsError70_WhichTheProgramHandles_AndNothingIsSent()
    {
        var (host, app) = await ServeAsync(ExecutionPolicyMode.Block);
        await using var _ = host;
        await using var __ = app;
        var called = 0;
        await using var server = await RunningApplication.StartAsync(target => target.MapGet("/hello", () =>
        {
            Interlocked.Increment(ref called);
            return "hello";
        }), TestContext.CancellationToken);

        var (status, body) = await GetAsync(app, "trapped", new Uri(server.Client.BaseAddress!, "/hello"));

        Assert.AreEqual(HttpStatusCode.OK, status);
        StringAssert.StartsWith(body, "\"70 ");
        Assert.AreEqual(0, called, "a refused call sends nothing");
    }

    [TestMethod]
    public async Task UnderHalt_Send_StopsTheProgram_WhateverItsHandler_AndNothingIsSent()
    {
        var (host, app) = await ServeAsync(ExecutionPolicyMode.Halt);
        await using var _ = host;
        await using var __ = app;
        var called = 0;
        await using var server = await RunningApplication.StartAsync(target => target.MapGet("/hello", () =>
        {
            Interlocked.Increment(ref called);
            return "hello";
        }), TestContext.CancellationToken);

        var (status, body) = await GetAsync(app, "trapped", new Uri(server.Client.BaseAddress!, "/hello"));

        Assert.AreEqual(HttpStatusCode.InternalServerError, status, body);
        StringAssert.Contains(body, "VBR50003");
        Assert.AreEqual(0, called, "a halted call sends nothing");
    }

    // the request's deadline ends the run while Send waits for a server that never answers: Send ends as a break, so the action's own handler (On Error
    // Resume Next) never runs, the called server sees its request aborted, and the one machine serves the next request.
    [TestMethod]
    public async Task TheRunsEnd_EndsASendThatWaits_AsABreak_TheServersRequestIsCancelled_AndTheMachineServesTheNextRequest()
    {
        var (host, app) = await ServeAsync(ExecutionPolicyMode.Allow,
            "--RDWeb:Pool:MinMachines", "1", "--RDWeb:Pool:MaxMachines", "1", "--RDWeb:Pool:RequestTimeout", "00:00:01");
        await using var _ = host;
        await using var __ = app;
        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await RunningApplication.StartAsync(target =>
        {
            target.MapGet("/slow", async (HttpContext context) =>
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, context.RequestAborted);
                }
                catch (OperationCanceledException)
                {
                    aborted.TrySetResult();
                }
            });
            target.MapGet("/hello", (HttpRequest request) => Results.Text($"hello {request.Headers["X-Caller"]}"));
        }, TestContext.CancellationToken);

        var (status, body) = await GetAsync(app, "trapped", new Uri(server.Client.BaseAddress!, "/slow"));

        // asserted before the wait for the server's side: a Send that ignored the run's end leaves that request open, and the pool abandons the machine.
        Assert.AreEqual(HttpStatusCode.InternalServerError, status, $"the run did not complete, and no handler answered 18: {body}");
        var problem = System.Text.Json.Nodes.JsonNode.Parse(body)!.AsObject();
        Assert.IsNull(problem["errorNumber"], "a break, not a run-time error");
        Assert.AreNotEqual(RDCore.Web.RDWebResources.Pool_MachineDidNotStop, (string?)problem["detail"],
            "the machine stopped at the break, before the pool abandoned it");
        await aborted.Task.WaitAsync(TestContext.CancellationToken);
        Assert.AreEqual((HttpStatusCode.OK, "\"200 hello RDWebHttp\""), await GetAsync(app, "fetch", new Uri(server.Client.BaseAddress!, "/hello")));
    }
}
