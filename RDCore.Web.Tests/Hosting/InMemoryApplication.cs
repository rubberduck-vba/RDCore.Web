using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Text;

namespace RDCore.Web.Tests.Hosting;

// an application served in memory, with no socket (TestServer), and the answers to what the test sends it.
internal sealed class InMemoryApplication : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly HttpClient _client;

    private InMemoryApplication(WebApplication app)
    {
        _app = app;
        _client = app.GetTestClient();
    }

    public static async Task<InMemoryApplication> StartAsync(Action<WebApplication> map, CancellationToken token)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var app = builder.Build();
        map(app);
        await app.StartAsync(token);
        return new InMemoryApplication(app);
    }

    public async Task<(HttpStatusCode Status, string Body)> GetAsync(string path, CancellationToken token)
    {
        using var response = await _client.GetAsync(path, token);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(token));
    }

    // a request that ends with an exception is a 500 whose body is the exception, which TestServer gives its client where Kestrel answers 500.
    public async Task<(HttpStatusCode Status, string Body)> PostAsync(string path, byte[] json, CancellationToken token, bool chunked = false)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, path);
        message.Content = new ByteArrayContent(json) { Headers = { ContentType = new("application/json") } };
        message.Headers.TransferEncodingChunked = chunked;
        try
        {
            using var response = await _client.SendAsync(message, token);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(token));
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            return (HttpStatusCode.InternalServerError, $"{exception.GetBaseException().GetType().Name}: {exception.GetBaseException().Message}");
        }
    }

    // the text's characters are sent as Latin-1, so that one past 0x7F is a byte that is not UTF-8.
    public Task<(HttpStatusCode Status, string Body)> PostAsync(string path, string json, CancellationToken token, bool chunked = false)
        => PostAsync(path, Encoding.Latin1.GetBytes(json), token, chunked);

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
