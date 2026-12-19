using System.Net;
using System.Text;

namespace RDCore.Web.Tests.Runtime.Http;

// a server in memory, which RDWebHttpClient sends to in place of the network: it records each request it is sent, headers and body included, and answers
// it with the test's function. The client calls it synchronously, as it calls SocketsHttpHandler.
internal sealed class FakeHttpHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> answer) : HttpMessageHandler
{
    // a request as the server saw it: its method, its URL, every header by name (the content's included), and its body's text.
    public sealed record Sent(string Method, Uri Url, IReadOnlyDictionary<string, string> Headers, string? Body);

    public List<Sent> Requests { get; } = [];

    public static HttpResponseMessage Answer(HttpStatusCode status, string text = "", string? contentType = "text/plain; charset=utf-8")
    {
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(text)) };
        if (contentType is not null)
        {
            response.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        }

        return response;
    }

    public static HttpResponseMessage Redirect(HttpStatusCode status, string location)
    {
        var response = Answer(status);
        response.Headers.TryAddWithoutValidation("Location", location);
        return response;
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in request.Headers.NonValidated.Concat(request.Content?.Headers.NonValidated ?? []))
        {
            headers[name] = string.Join(", ", values);
        }

        string? body = null;
        if (request.Content is { } content)
        {
            using var reader = new StreamReader(content.ReadAsStream(cancellationToken), Encoding.UTF8);
            body = reader.ReadToEnd();
        }

        lock (Requests)
        {
            Requests.Add(new Sent(request.Method.Method, request.RequestUri!, headers, body));
        }

        return answer(request, cancellationToken);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => throw new AssertFailedException("the client sends synchronously");
}
