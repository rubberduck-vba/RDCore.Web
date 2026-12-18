using Microsoft.AspNetCore.Builder;
using RDCore.Runtime.Hosting;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Host;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The host's own settings on the real disk: the host's <c>appsettings.json</c> beside its assembly, the application's in a temp folder, and ASP.NET Core
/// reading both. An integration test, so it is <c>Slow</c> and pull requests skip it; <see cref="RDWebHostApplicationTests"/> holds the unit tests of the
/// order, with the files in memory.
/// </summary>
[TestClass]
[TestCategory("Slow")]
public sealed class RDWebHostApplicationIntegrationTests
{
    public TestContext TestContext { get; set; } = null!;

    private static readonly Func<string, ComposedProgramOptions, CancellationToken, Task<IComposedProgram>> NoLoad
        = (_, _, _) => throw new AssertFailedException("no composition is given");

    // an application's folder of its own, which is not the host's: the host's appsettings.json is beside its assembly, as a publish has it, and says Warning.
    [TestMethod]
    [DataRow(null, null, "Warning")]
    [DataRow("Error", null, "Error")]
    [DataRow("Error", "Critical", "Critical")]
    public async Task Integration_TheHostsOwnSettings_ApplyWhereverItIsStartedFrom_UnderTheApplicationsFile_WhichIsUnderTheCommandLine(
        string? file, string? commandLine, string expected)
    {
        const string key = "Logging:LogLevel:Microsoft.AspNetCore";
        var folder = Directory.CreateTempSubdirectory("rdweb-app-");
        try
        {
            if (file is not null)
            {
                await File.WriteAllTextAsync(Path.Combine(folder.FullName, "appsettings.json"),
                    $$"""{ "Logging": { "LogLevel": { "Microsoft.AspNetCore": "{{file}}" } } }""", TestContext.CancellationToken);
            }

            await using var host = await RDWebHostApplication.CreateAsync(
                new WebApplicationOptions
                {
                    Args = commandLine is null ? [] : [$"--{key}", commandLine], ContentRootPath = folder.FullName, EnvironmentName = "Production",
                },
                NoLoad, TestContext.CancellationToken);

            Assert.AreEqual(expected, host.Application.Configuration[key]);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
