using System.Text;

namespace RDCore.Web.Runtime.Http;

// RDWeb's HttpRequestMessage: a method, an absolute http or https URL, the credential it names, its timeout, the code's own headers, and a body of text or
// of form fields. RDWebHttpClient makes one (Create) and sends it (Send), as often as the code sends it.
internal sealed class RDWebHttpRequest(string method, string url, Uri uri, RDWebHttpCredential? credential, int timeoutMs)
{
    // the headers the code may not set: the client's credentials, the cookies it never sends, and what frames the message, which the client writes.
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization", "Proxy-Authorization", "Cookie", "Content-Length", "Transfer-Encoding",
    };

    // the content type of a text body the code gives none for.
    public const string DefaultContentType = "text/plain; charset=utf-8";

    private readonly List<(string Name, string Value)> _headers = [];
    private List<(string Name, string Value)>? _form;

    public string Method { get; } = method;

    public string Url { get; } = url;

    public Uri Uri { get; } = uri;

    public RDWebHttpCredential? Credential { get; } = credential;

    // milliseconds; 0 leaves the call to the run's deadline.
    public int TimeoutMs { get; set; } = timeoutMs;

    public IReadOnlyList<(string Name, string Value)> Headers => _headers;

    // the body: text with its content type, form fields, or none.
    public string? Text { get; private set; }

    public string ContentType { get; private set; } = string.Empty;

    public IReadOnlyList<(string Name, string Value)>? Form => _form;

    // replaces the header of that name, in any case; null when it is set, and what is wrong otherwise.
    public string? SetHeader(string name, string value)
    {
        if (!RDWebHttpSyntax.IsToken(name))
        {
            return $"'{name}' is not a header name";
        }

        if (Reserved.Contains(name) || (Credential is { Kind: RDWebHttpCredentialKind.Header } header
            && string.Equals(header.HeaderName, name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"the client sets the {name} header itself";
        }

        if (!RDWebHttpSyntax.IsHeaderValue(value))
        {
            return $"the value of the {name} header has a character a header cannot hold";
        }

        _headers.RemoveAll(header => string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase));
        _headers.Add((name, value));
        return null;
    }

    // the body is the text, sent as UTF-8; null when it is set, and what is wrong otherwise.
    public string? SetText(string text, string contentType = DefaultContentType)
    {
        if (_form is not null)
        {
            return "the request's body is form fields";
        }

        if (!RDWebHttpSyntax.IsHeaderValue(contentType) || contentType.Length == 0)
        {
            return $"'{contentType}' is not a content type";
        }

        (Text, ContentType) = (text, contentType);
        return null;
    }

    // a field of the body, application/x-www-form-urlencoded, after those added before it; null when it is added, and what is wrong otherwise.
    public string? AddFormField(string name, string value)
    {
        if (Text is not null)
        {
            return "the request's body is text";
        }

        if (name.Length == 0)
        {
            return "the field's name is empty";
        }

        (_form ??= []).Add((name, value));
        return null;
    }

    // the body as it is sent, with its content type; null for none.
    public (byte[] Bytes, string ContentType)? Body()
        => Text is not null ? (Encoding.UTF8.GetBytes(Text), ContentType)
            : _form is not null ? (Encoding.ASCII.GetBytes(string.Join('&', _form.Select(field
                => $"{RDWebHttpSyntax.UrlEncode(field.Name)}={RDWebHttpSyntax.UrlEncode(field.Value)}"))), "application/x-www-form-urlencoded")
            : null;
}

// RDWeb's HttpResponseMessage: what the server answered, read whole.
internal sealed class RDWebHttpResponse(int statusCode, string reasonPhrase, IReadOnlyList<(string Name, string Value)> headers, string text)
{
    public int StatusCode { get; } = statusCode;

    public string ReasonPhrase { get; } = reasonPhrase;

    public bool IsSuccessStatusCode => StatusCode is >= 200 and <= 299;

    public string Text { get; } = text;

    public string ContentType => Header("Content-Type");

    // each header on a line of its own, its values joined by ", ", the lines separated by a carriage return and a line feed.
    public string AllHeaders => string.Join("\r\n", headers.Select(header => $"{header.Name}: {header.Value}"));

    // a header's values joined by ", ", by its name in any case; an empty string when it is absent.
    public string Header(string name)
        => headers.FirstOrDefault(header => string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase)).Value ?? string.Empty;
}

// what HTTP accepts as a method, a header name and a header value (RFC 9110), and RFC 3986's percent-encoding.
internal static class RDWebHttpSyntax
{
    private const string TokenSymbols = "!#$%&'*+-.^_`|~";
    private const string Unreserved = "-._~";

    public static bool IsToken(string text) => text.Length > 0 && text.All(c => char.IsAsciiLetterOrDigit(c) || TokenSymbols.Contains(c));

    // visible ASCII, spaces and tabs: no line break, which would end the header, and nothing a header cannot carry as ASCII.
    public static bool IsHeaderValue(string text) => text.All(c => c is '\t' or (>= ' ' and <= '~'));

    // the UTF-8 bytes of the text, each one that is not an unreserved character written %XX; a lone surrogate is U+FFFD's bytes, as UTF-8 writes it.
    public static string UrlEncode(string text)
    {
        var encoded = new StringBuilder(text.Length);
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            var c = (char)b;
            if (b < 0x80 && (char.IsAsciiLetterOrDigit(c) || Unreserved.Contains(c)))
            {
                encoded.Append(c);
            }
            else
            {
                encoded.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return encoded.ToString();
    }
}
