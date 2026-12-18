using Microsoft.AspNetCore.Builder;
using RDCore.Web.Host;
using RDCore.Web.Tests.Hosting;
using System.Net;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// An object held in a record's field, in a program the host serves: the composition <c>rdc compose</c> wrote from <c>Samples/RDWebRecords</c>, whose only
/// controller, <c>RecordsController</c>, reads the object of a record's field by Let, and whose class <c>Quiet</c> has a default member. An integration test:
/// it reads the composition from disk and binds a real loopback socket, so it is <c>Slow</c> and pull requests skip it, as they do
/// <see cref="RDWebHostApplicationIntegrationTests"/>; the file system and the network are never fast or reliable enough for CI.
/// </summary>
[TestClass]
[TestCategory("Slow")]
public sealed class RDWebRecordsControllerIntegrationTests
{
    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebRecords.rdcomposition");

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task ARecordsObjectField_ReadByLet_AsTheFirstRequest_IsItsDefaultMembersValue_NotError91()
    {
        await using var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", Composition],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = "Production",
            },
            TestContext.CancellationToken);
        host.Application.Urls.Add("http://127.0.0.1:0");
        await using var app = await RunningApplication.StartAsync(host.Application, _ => { }, TestContext.CancellationToken);

        using var response = await app.Client.GetAsync("api/records/field", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, "v = p.C raised error 91 on SDK 0.4.0-alpha: the field's value was a Nothing that held an object");
        Assert.AreEqual("42", await response.Content.ReadAsStringAsync(TestContext.CancellationToken), "the value of Quiet's default member");
    }
}
