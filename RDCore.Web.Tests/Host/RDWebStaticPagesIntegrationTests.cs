using Microsoft.AspNetCore.Builder;
using RDCore.Web.Host;
using RDCore.Web.Tests.Hosting;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The host's pages from a web root on the real disk, over a real socket: an address written to reach a file outside the web root, or a hidden one, and a page
/// that changes. Integration tests, so they are <c>Slow</c> and pull requests skip them; <see cref="RDWebStaticPagesTests"/> holds the unit tests.
/// </summary>
[TestClass]
[TestCategory("Slow")]
public sealed class RDWebStaticPagesIntegrationTests
{
    public TestContext TestContext { get; set; } = null!;

    private const string Hidden = "not to be served";

    // the application's folder, with secret.html in it, and the web root beside that file: a page, a folder's page, and a hidden file.
    private static DirectoryInfo Folder()
    {
        var folder = Directory.CreateTempSubdirectory("rdweb-pages-");
        var webRoot = folder.CreateSubdirectory("wwwroot");
        File.WriteAllText(Path.Combine(folder.FullName, "secret.html"), Hidden);
        File.WriteAllText(Path.Combine(webRoot.FullName, "about.html"), "about");
        File.WriteAllText(Path.Combine(webRoot.FullName, ".secret.html"), Hidden);
        File.WriteAllText(Path.Combine(webRoot.CreateSubdirectory("a").FullName, "b.html"), Hidden);
        return folder;
    }

    private Task<RDWebHostApplication> CreateAsync(DirectoryInfo folder)
        => RDWebHostApplication.CreateAsync(
            new WebApplicationOptions { Args = RDWebStaticPagesTests.Pages, ContentRootPath = folder.FullName, EnvironmentName = "Production" },
            (_, _, _) => throw new AssertFailedException("no composition is given"), TestContext.CancellationToken, new InMemoryFileProvider());

    private Task<RunningApplication> StartAsync(RDWebHostApplication host)
    {
        host.Application.Urls.Add("http://127.0.0.1:0");
        return RunningApplication.StartAsync(host.Application, _ => { }, TestContext.CancellationToken);
    }

    // the whole answer to a GET of the address as it is written, which an HTTP client would clean up.
    private async Task<string> AnswerAsync(Uri server, string address)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(server.Host, server.Port, TestContext.CancellationToken);
        await using var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {address} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n"),
            TestContext.CancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(TestContext.CancellationToken);
    }

    [TestMethod]
    [DataRow("/%2e%2e/secret", "404")]
    [DataRow("/../secret", "404")]
    [DataRow("/..%5Csecret", "404")]
    [DataRow("/a%2Fb", "404")]
    [DataRow("/secret%00", "400")]
    [DataRow("/.secret", "404")]
    [DataRow("/secret::$DATA", "404")]
    [DataRow("/about.html::$DATA", "404")]
    [DataRow("/about::$DATA", "404")]
    public async Task Integration_AnOddAddress_ReachesNothingOutsideTheWebRoot(string address, string status)
    {
        var folder = Folder();
        try
        {
            await using var host = await CreateAsync(folder);
            await using var app = await StartAsync(host);

            var page = await AnswerAsync(app.Client.BaseAddress!, "/about");
            var odd = await AnswerAsync(app.Client.BaseAddress!, address);

            StringAssert.StartsWith(page, "HTTP/1.1 200 ", "the web root is the folder's");
            StringAssert.StartsWith(odd, $"HTTP/1.1 {status} ");
            Assert.DoesNotContain(Hidden, odd);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [TestMethod]
    public async Task Integration_APage_IsAnswered304_UntilItsFileChanges()
    {
        var folder = Folder();
        try
        {
            await using var host = await CreateAsync(folder);
            await using var app = await StartAsync(host);
            using var first = await app.Client.GetAsync("about", TestContext.CancellationToken);
            app.Client.DefaultRequestHeaders.IfNoneMatch.Add(first.Headers.ETag!);

            using var same = await app.Client.GetAsync("about", TestContext.CancellationToken);
            var file = Path.Combine(folder.FullName, "wwwroot", "about.html");
            var written = File.GetLastWriteTimeUtc(file);
            await File.WriteAllTextAsync(file, "again", TestContext.CancellationToken);
            File.SetLastWriteTimeUtc(file, written.AddMinutes(1));
            using var changed = await app.Client.GetAsync("about", TestContext.CancellationToken);

            Assert.AreEqual(HttpStatusCode.NotModified, same.StatusCode);
            Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode);
            Assert.AreEqual("again", await changed.Content.ReadAsStringAsync(TestContext.CancellationToken));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
