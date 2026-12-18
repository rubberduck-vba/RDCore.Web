using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;

namespace RDCore.Web.Runtime.Http;

// how a call of HttpClient.Send ended: the server's response, a failed exchange (an HttpError, with what the client knows of it), or the run's
// cancellation, which is a break.
internal readonly record struct RDWebHttpOutcome(RDWebHttpResponse? Response, HttpError? Error, string Verbose, bool IsCancelled)
{
    public static RDWebHttpOutcome Answered(RDWebHttpResponse response) => new(response, null, string.Empty, false);

    public static RDWebHttpOutcome Failed(HttpError error, string verbose) => new(null, error, verbose, false);

    public static RDWebHttpOutcome Cancelled { get; } = new(null, null, string.Empty, true);
}

// RDWeb's HTTP client: one HttpClient over one SocketsHttpHandler for the host application, which follows redirects itself so that a credential goes only
// to the hosts it lists. The tests give it a handler and a clock of their own (the internal constructor).
internal sealed class RDWebHttpClient : IDisposable
{
    public const int MaxRedirects = 5;

    // what frames the message: a header credential cannot be one.
    private static readonly HashSet<string> FramingHeaders = new(StringComparer.OrdinalIgnoreCase) { "Content-Length", "Transfer-Encoding" };

    private static readonly string Version
        = typeof(RDWebHttpClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    private readonly HttpClient _client;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, RDWebHttpCredential> _credentials;

    public RDWebHttpClient(RDWebHttpOptions options)
        : this(options, NewHandler(), TimeProvider.System)
    {
    }

    internal RDWebHttpClient(RDWebHttpOptions options, HttpMessageHandler handler, TimeProvider time)
    {
        try
        {
            if (options.DefaultTimeoutMs < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), options.DefaultTimeoutMs, RDWebHttpResources.Options_InvalidTimeout);
            }

            if (options.MaxResponseBytes is < 1 or > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(options), options.MaxResponseBytes, RDWebHttpResources.Options_InvalidMaxResponseBytes);
            }

            _credentials = new Dictionary<string, RDWebHttpCredential>(options.Credentials.Select(Named), StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            handler.Dispose();
            throw;
        }

        DefaultTimeoutMs = options.DefaultTimeoutMs;
        _time = time;
        _client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = options.MaxResponseBytes,
        };
        _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RDCore.Web", Version));
    }

    public int DefaultTimeoutMs { get; }

    // one connection pool for every call, each connection retired after two minutes so that a name is resolved again; redirects are the client's own.
    private static SocketsHttpHandler NewHandler() => new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
        ConnectTimeout = TimeSpan.FromSeconds(10),
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        UseCookies = false,
    };

    // a credential as the client keeps it: named by its key, its hosts as a request's URL gives its host. A credential that cannot be sent fails the
    // host's start, naming it and never its secret.
    private static KeyValuePair<string, RDWebHttpCredential> Named(KeyValuePair<string, RDWebHttpCredential> configured)
    {
        var (name, credential) = configured;
        string Message(string format, params object[] values) => string.Format(System.Globalization.CultureInfo.CurrentCulture, format, [name, .. values]);

        if (credential.Secret.Length == 0 || !RDWebHttpSyntax.IsHeaderValue(credential.Secret))
        {
            throw new ArgumentException(Message(RDWebHttpResources.Credential_NoSecret), nameof(RDWebHttpOptions.Credentials));
        }

        if (credential.Hosts.Length == 0)
        {
            throw new ArgumentException(Message(RDWebHttpResources.Credential_NoHosts), nameof(RDWebHttpOptions.Credentials));
        }

        var hosts = new List<string>();
        foreach (var host in credential.Hosts)
        {
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown || !Uri.TryCreate($"https://{host}/", UriKind.Absolute, out var uri))
            {
                throw new ArgumentException(Message(RDWebHttpResources.Credential_InvalidHost, host), nameof(RDWebHttpOptions.Credentials));
            }

            hosts.Add(uri.IdnHost);
        }

        if (credential.Kind == RDWebHttpCredentialKind.Basic && credential.User.Length == 0)
        {
            throw new ArgumentException(Message(RDWebHttpResources.Credential_NoUser), nameof(RDWebHttpOptions.Credentials));
        }

        if (credential.Kind == RDWebHttpCredentialKind.Header
            && (!RDWebHttpSyntax.IsToken(credential.HeaderName) || FramingHeaders.Contains(credential.HeaderName)))
        {
            throw new ArgumentException(Message(RDWebHttpResources.Credential_InvalidHeaderName), nameof(RDWebHttpOptions.Credentials));
        }

        return new(name, new RDWebHttpCredential
        {
            Name = name,
            Kind = credential.Kind,
            Secret = credential.Secret,
            Hosts = [.. hosts],
            User = credential.User,
            HeaderName = credential.HeaderName,
        });
    }

    // HttpClient.CreateRequest: the request, or error 5 for a method, a URL or a credential name that is not one, and error 70 for a credential that is not
    // sent to the URL's host.
    public RDWebHttpRequest? Create(string method, string url, string credentialName, out int number, out string detail)
    {
        (number, detail) = (0, string.Empty);
        RDWebHttpCredential? credential = null;
        if (!RDWebHttpSyntax.IsToken(method))
        {
            (number, detail) = (5, $"'{method}' is not an HTTP method");
        }
        else if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            (number, detail) = (5, $"'{url}' is not an absolute http or https URL");
        }
        else if (credentialName.Length > 0 && !_credentials.TryGetValue(credentialName, out credential))
        {
            (number, detail) = (5, $"no credential is named '{credentialName}'");
        }
        else if (credential is not null && !IsSentTo(credential, uri))
        {
            (number, detail) = (70, $"the credential '{credential.Name}' is not sent to {uri.Scheme}://{uri.IdnHost}");
        }
        else
        {
            return new RDWebHttpRequest(method, url, uri, credential, DefaultTimeoutMs);
        }

        return null;
    }

    // a credential goes to a host it lists, over https only.
    private static bool IsSentTo(RDWebHttpCredential credential, Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps && credential.Hosts.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase);

    // HttpClient.Send: the server's answer, after up to MaxRedirects redirects, within the request's timeout and the run's.
    public RDWebHttpOutcome Send(RDWebHttpRequest request, CancellationToken run)
    {
        using var own = request.TimeoutMs > 0 ? new CancellationTokenSource(TimeSpan.FromMilliseconds(request.TimeoutMs), _time) : null;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(run, own?.Token ?? CancellationToken.None);
        var (method, uri, withBody) = (request.Method, request.Uri, true);
        try
        {
            for (var hop = 0; ; hop++)
            {
                using var message = MessageOf(request, method, uri, withBody);
                using var response = _client.Send(message, HttpCompletionOption.ResponseContentRead, linked.Token);
                if (hop == MaxRedirects || NextHop(response, uri) is not { } next)
                {
                    return RDWebHttpOutcome.Answered(Read(response, linked.Token));
                }

                // 301, 302 and 303 are followed with a GET and no body; 307 and 308 with the same method and body.
                if ((int)response.StatusCode is 301 or 302 or 303)
                {
                    (method, withBody) = ("GET", false);
                }

                uri = next;
            }
        }
        catch (Exception exception) when (run.IsCancellationRequested && exception is OperationCanceledException or HttpRequestException)
        {
            return RDWebHttpOutcome.Cancelled;
        }
        catch (OperationCanceledException)
        {
            // the request's own timeout, or the handler's connect timeout.
            return RDWebHttpOutcome.Failed(HttpError.httpTimeout, own?.IsCancellationRequested == true
                ? $"{method} {Logged(uri)}: no answer in {request.TimeoutMs} ms"
                : $"{method} {Logged(uri)}: the connection timed out");
        }
        catch (HttpRequestException exception)
        {
            return RDWebHttpOutcome.Failed(ErrorOf(exception.HttpRequestError), $"{method} {Logged(uri)}: {MessageOf(exception)}");
        }
    }

    private static HttpError ErrorOf(HttpRequestError error) => error switch
    {
        HttpRequestError.NameResolutionError => HttpError.httpNameNotResolved,
        HttpRequestError.ConnectionError or HttpRequestError.ProxyTunnelError or HttpRequestError.UserAuthenticationError => HttpError.httpCannotConnect,
        HttpRequestError.SecureConnectionError => HttpError.httpSecureFailure,
        HttpRequestError.ConfigurationLimitExceeded => HttpError.httpResponseTooLarge,
        HttpRequestError.HttpProtocolError or HttpRequestError.InvalidResponse or HttpRequestError.VersionNegotiationError
            or HttpRequestError.ExtendedConnectNotSupported => HttpError.httpInvalidResponse,
        _ => HttpError.httpConnectionDropped,
    };

    // the exception's message and its cause's, which says what failed (a refused connection, a certificate).
    private static string MessageOf(HttpRequestException exception)
        => exception.InnerException is { Message: var cause } && cause != exception.Message ? $"{exception.Message} {cause}" : exception.Message;

    // one hop's message: the code's headers on every hop, the credential only on a hop to a host it lists.
    private static HttpRequestMessage MessageOf(RDWebHttpRequest request, string method, Uri uri, bool withBody)
    {
        var message = new HttpRequestMessage(new HttpMethod(method), uri)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };

        if (withBody && request.Body() is var (bytes, contentType))
        {
            message.Content = new ByteArrayContent(bytes);
            message.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        }

        // a content header goes with the body, and is not sent without one.
        foreach (var (name, value) in request.Headers)
        {
            if (!message.Headers.TryAddWithoutValidation(name, value) && message.Content is { } content)
            {
                content.Headers.Remove(name);
                content.Headers.TryAddWithoutValidation(name, value);
            }
        }

        if (request.Credential is { } credential && IsSentTo(credential, uri))
        {
            var (header, value) = credential.Kind switch
            {
                RDWebHttpCredentialKind.Basic
                    => ("Authorization", $"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"{credential.User}:{credential.Secret}"))}"),
                RDWebHttpCredentialKind.Header => (credential.HeaderName, credential.Secret),
                _ => ("Authorization", $"Bearer {credential.Secret}"),
            };
            message.Headers.Remove(header);
            message.Headers.TryAddWithoutValidation(header, value);
        }

        return message;
    }

    // where a redirect sends the request next: null for a response that is not one, one with no location, and a hop from https to http, whose 3xx is the
    // answer.
    private static Uri? NextHop(HttpResponseMessage response, Uri uri)
    {
        if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not { } location)
        {
            return null;
        }

        var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
        return next.Scheme == Uri.UriSchemeHttps || (next.Scheme == Uri.UriSchemeHttp && uri.Scheme == Uri.UriSchemeHttp) ? next : null;
    }

    // the response, read whole: its headers and its content's, and its text, decoded by its byte order mark, else its charset, else as UTF-8.
    private static RDWebHttpResponse Read(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var headers = new List<(string, string)>();
        foreach (var (name, values) in response.Headers.NonValidated.Concat(response.Content.Headers.NonValidated))
        {
            headers.Add((name, string.Join(", ", values)));
        }

        using var stream = response.Content.ReadAsStream(cancellationToken);
        using var reader = new StreamReader(stream, EncodingOf(response.Content.Headers.ContentType?.CharSet), detectEncodingFromByteOrderMarks: true);
        return new RDWebHttpResponse((int)response.StatusCode, response.ReasonPhrase ?? string.Empty, headers, reader.ReadToEnd());
    }

    // the charset's encoding: one .NET has, else a Windows code page (windows-1252); UTF-8 for none, and for one .NET does not support (UTF-7).
    private static Encoding EncodingOf(string? charset)
    {
        if (charset?.Trim('"', ' ') is not { Length: > 0 } name)
        {
            return Encoding.UTF8;
        }

        try
        {
            return Encoding.GetEncoding(name);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
        }

        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.UTF8;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return Encoding.UTF8;
        }
    }

    // a URL as an error's text gives it: its scheme, host, port and path, never its user name, password or query, which can hold a key.
    private static string Logged(Uri uri) => uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);

    public void Dispose() => _client.Dispose();
}
