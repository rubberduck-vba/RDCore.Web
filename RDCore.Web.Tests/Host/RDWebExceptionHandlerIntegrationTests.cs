using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using RDCore.Runtime.Hosting;
using RDCore.Web.Host;
using RDCore.Web.Tests.Hosting;
using System.Net;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The exception handler of an RD-VBA program: the composition <c>rdc compose</c> wrote from <c>Samples/RDWebErrors</c>, whose <c>Program.Run</c> names
/// <c>Errors.AnswerTo</c>, which answers an error with a <c>409</c> that has its number. An integration test, in the Slow category: it loads the
/// composition's file and makes machines of the program. It is served in memory, with no socket.
/// </summary>
[TestClass]
[TestCategory("Slow")]
public sealed class RDWebExceptionHandlerIntegrationTests
{
    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebErrors.rdcomposition");

    // vbObjectError, which the sample's own numbers are added to.
    private const int ObjectError = -2147221504;

    public TestContext TestContext { get; set; } = null!;

    private async Task<(HttpStatusCode Status, string Body)> GetAsync(string path, RDWebFailureResponseTests.Recorder log)
    {
        await using var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", Composition], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Development",
            },
            ComposedProgramFile.LoadAsync, TestContext.CancellationToken, new InMemoryFileProvider(), builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Logging.ClearProviders();
                builder.Logging.AddProvider(log);
            });
        await host.Application.StartAsync(TestContext.CancellationToken);
        using var client = host.Application.GetTestClient();
        using var response = await client.GetAsync(path, TestContext.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    // the number is the whole error number: an error of the program's own is vbObjectError plus the sample's.
    [TestMethod]
    [DataRow("api/errors/action", ObjectError + 1, DisplayName = "the action")]
    [DataRow("api/errors/filtered", ObjectError + 2, DisplayName = "a filter")]
    [DataRow("api/parts", ObjectError + 3, DisplayName = "a service's function")]
    [DataRow("api/broken", ObjectError + 4, DisplayName = "a Class_Initialize")]
    [DataRow("api/errors/unwritable", 13, DisplayName = "a value with no JSON")]
    [DataRow("api/hooked/silent", ObjectError + 5, DisplayName = "an OnError that gives Nothing")]
    [DataRow("api/hooked/raises", ObjectError + 7, DisplayName = "an OnError that raises an error")]
    public async Task AnErrorNothingAnswered_IsAnsweredByTheProgramsFunction_GivenItsNumber(string path, int number)
    {
        var (status, body) = await GetAsync(path, new());

        Assert.AreEqual(HttpStatusCode.Conflict, status, body);
        Assert.AreEqual($"error {number}", (string?)JsonNode.Parse(body)!["detail"], body);
    }

    [TestMethod]
    [DataRow("api/errors/declined", ObjectError + 901, "not answered by Errors.AnswerTo.", DisplayName = "the function gives Nothing")]
    [DataRow("api/errors/failed", ObjectError + 902, "; Errors.AnswerTo did not complete: RuntimeError, error -2147220601.",
        DisplayName = "the function raises an error")]
    public async Task AFunctionThatGivesNoAnswer_LeavesTheErrorsOwn500(string path, int number, string logged)
    {
        var log = new RDWebFailureResponseTests.Recorder();

        var (status, body) = await GetAsync(path, log);

        Assert.AreEqual(HttpStatusCode.InternalServerError, status, body);
        Assert.AreEqual(number, (int?)JsonNode.Parse(body)!["errorNumber"], body);
        var line = Assert.ContainsSingle(log.OfRDWeb);
        StringAssert.Contains(line.Message, $"run-time error {number} ");
        StringAssert.EndsWith(line.Message, logged);
    }
}
