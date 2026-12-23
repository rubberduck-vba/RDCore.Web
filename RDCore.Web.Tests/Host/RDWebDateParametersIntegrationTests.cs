using RDCore.Runtime.Hosting;
using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Workspace;
using RDCore.Web.Endpoints;
using RDCore.Web.Hosting;
using RDCore.Web.Machines;
using RDCore.Web.Tests.Hosting;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The <c>Date</c> parameters of an RD-VBA program: the composition <c>rdc compose</c> wrote from <c>Samples/RDWebDates</c>, its actions run on a machine
/// of the pool and on a kept one. An integration test, in the Slow category: it loads the composition's file, makes machines of the program and binds a
/// loopback socket.
/// </summary>
[TestClass]
[TestCategory("Slow")]
public sealed class RDWebDateParametersIntegrationTests
{
    // the first day a Date has, and two before it: the last second of the year before, and .NET's own first day.
    private const string FirstDate = "0100-01-01T00:00:00";
    private static readonly string[] TooEarly = ["0099-12-31T23:59:59", "0001-01-01T00:00:00"];

    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebDates.rdcomposition");

    // where a request gives its Date: the path under the controller's route, and the body of a POST.
    private static readonly (string Name, Func<string, string> Path, Func<string, string>? Body)[] Sources =
    [
        ("route", date => $"route/{Uri.EscapeDataString(date)}", null),
        ("query", date => $"query?given={Uri.EscapeDataString(date)}", null),
        ("body", _ => "body", date => $"\"{date}\""),
        ("member", _ => "member", date => $"{{\"Arrival\":\"{date}\"}}"),
    ];

    // the program, and how many machines it made.
    private sealed class CountedProgram(IComposedProgram program) : IComposedProgram
    {
        private int _made;

        public int Made => Volatile.Read(ref _made);

        public IReadOnlyList<RDCoreDocument> Documents => program.Documents;

        public ValueTask<IProgramMachine> CreateMachineAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _made);
            return program.CreateMachineAsync(cancellationToken);
        }

        public ValueTask DisposeAsync() => program.DisposeAsync();
    }

    public TestContext TestContext { get; set; } = null!;

    // the program's actions, on machines of the pool or on the kept machine whose key the route gives.
    private static RDWebEndpoint[] EndpointsOf(string controllerRoute, string? key)
    {
        return
        [
            Endpoint("FromRoute", ["given"], RDWebAnnotations.HttpGet, "route/{given}"),
            Endpoint("FromQuery", ["given"], RDWebAnnotations.HttpGet, "query"),
            Endpoint("FromBody", ["given"], RDWebAnnotations.HttpPost, "body", "given"),
            Endpoint("FromMember", ["reserved"], RDWebAnnotations.HttpPost, "member", "reserved"),
            Endpoint("Visit", [], RDWebAnnotations.HttpPost, "visits"),
            .. key is null ? Array.Empty<RDWebEndpoint>() : [Endpoint("Visit", [], RDWebAnnotations.HttpPost, "new", makesMachine: true)],
        ];

        RDWebEndpoint Endpoint(string procedure, string[] parameters, string method, string route, string? body = null, bool makesMachine = false)
            => RDWebEndpoint.FromAnnotation("DatesController", controllerRoute, procedure, parameters, method, route, body, key, makesMachine)!;
    }

    // every request is sent and logged before any is asserted, so a failure lists each one that was not answered as it should be. A kept machine's visits
    // are counted after each refusal: a program that lost its state counts from 1 again.
    [TestMethod]
    [DataRow(false, DisplayName = "on a machine of the pool")]
    [DataRow(true, DisplayName = "on a kept machine")]
    public async Task ADateBeforeTheYear100_IsError6_AndTheSameMachineServesTheNextRequest(bool kept)
    {
        var token = TestContext.CancellationToken;
        await using var program = new CountedProgram(await ComposedProgramFile.LoadAsync(Composition, new ComposedProgramOptions(), token));
        await using var pool = await RDWebMachinePool.StartAsync(program, new() { MinMachines = 0, MaxMachines = 1 }, token);
        await using var keptMachines = new RDWebKeptMachines(program, new());
        var endpoints = kept ? EndpointsOf("kept/{key}", "key") : EndpointsOf("pooled", null);
        await using var app = await RunningApplication.StartAsync(routes => routes.MapRDWebEndpoints(endpoints, pool, keptMachines), token);
        var root = kept ? "kept/k1" : "pooled";
        var wrong = new List<string>();
        var visits = 0;

        if (kept)
        {
            await SendAsync("the machine is made", "new", string.Empty, $"200 {++visits}");
        }

        foreach (var (name, path, body) in Sources)
        {
            await SendAsync($"{name}, {FirstDate}", path(FirstDate), body?.Invoke(FirstDate), $"200 \"{FirstDate}\"");
            foreach (var date in TooEarly)
            {
                await SendAsync($"{name}, {date}", path(date), body?.Invoke(date), "500 error 6");
                await SendAsync($"{name}, the request after {date}", path(FirstDate), body?.Invoke(FirstDate), $"200 \"{FirstDate}\"");
                if (kept)
                {
                    await SendAsync($"{name}, the visits after {date}", "visits", string.Empty, $"200 {++visits}");
                }
            }
        }

        Assert.IsEmpty(wrong, string.Join(Environment.NewLine, wrong));

        // a request with a body is a POST, and one with none a GET. Every request of a row is served by the one machine its first request made.
        async Task SendAsync(string what, string path, string? json, string expected)
        {
            using var message = new HttpRequestMessage(json is null ? HttpMethod.Get : HttpMethod.Post, $"{root}/{path}");
            if (json is not null)
            {
                message.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            using var response = await app.Client.SendAsync(message, token);
            var answer = $"{(int)response.StatusCode} {AnswerOf(await response.Content.ReadAsStringAsync(token))}, machines {program.Made}";
            TestContext.WriteLine($"ROW {root}, {what}: {answer}");
            if (answer != $"{expected}, machines 1")
            {
                wrong.Add($"{what}: expected {expected}, machines 1; got {answer}");
            }
        }
    }

    // the run-time error of a problem details body, or the body as it is.
    private static string AnswerOf(string body)
    {
        try
        {
            return JsonNode.Parse(body) is JsonObject problem && problem["errorNumber"] is { } number ? $"error {number}" : body;
        }
        catch (JsonException)
        {
            return body.Length == 0 ? "(no body)" : body;
        }
    }
}
