using RDCore.SDK.Extensibility.Libraries;
using RDCore.SDK.Runtime.Abstract.Execution;
using RDCore.Web.Runtime.Http;
using System.Text.Json.Nodes;

namespace RDCore.Web.Runtime;

/// <summary>
/// Makes the provider of the RDWeb library's calls in a runtime session: <c>RDWeb.Results</c>, the request's context, the host's
/// configuration, the builder that <c>Program.Run</c> is given, and the HTTP client (<c>RDWeb.HttpClient</c>).
/// </summary>
/// <remarks>
/// The factory holds the HTTP client that every session it makes a provider for calls out through, and disposing the factory disposes it. RDWeb's host makes
/// one factory for each application, with the options of its configuration; an environment host makes one for its process, with the default options, no
/// credential and an empty configuration.
/// </remarks>
public sealed class RDWebLibraryFactory : IExtensionLibraryFactory, IDisposable
{
    private readonly RDWebHttpClient _http;

    /// <summary>
    /// Makes the factory with the HTTP client's default options, no credential, and an empty configuration.
    /// </summary>
    public RDWebLibraryFactory()
        : this(new RDWebHttpOptions())
    {
    }

    /// <summary>
    /// Makes the factory with the HTTP client's options, and an empty configuration.
    /// </summary>
    /// <param name="httpOptions">The options of the HTTP client, which the host binds from <c>RDWeb:Http</c>.</param>
    /// <exception cref="ArgumentException">An option is out of its range, or a credential cannot be sent: the message names it, never its secret.</exception>
    public RDWebLibraryFactory(RDWebHttpOptions httpOptions)
        : this(new RDWebHttpClient(httpOptions))
    {
    }

    // the host's: settings is its configuration, each value a string by its key, read here once.
    internal RDWebLibraryFactory(RDWebHttpOptions httpOptions, JsonObject settings)
        : this(new RDWebHttpClient(httpOptions), settings)
    {
    }

    // the tests' client, over a handler and a clock of their own.
    internal RDWebLibraryFactory(RDWebHttpClient http, JsonObject? settings = null)
    {
        _http = http;
        Configuration = RDWebConfiguration.Of(settings);
    }

    internal RDWebHttpClient Http => _http;

    // what every session's RDWeb.Configuration reads: it never changes, so the sessions share it.
    internal RDWebConfiguration Configuration { get; }

    /// <inheritdoc/>
    public IExternalCallProvider Create(IRuntimeSession session, IExtensionRuntime runtime) => new RDWebCallProvider(runtime, session, _http, Configuration);

    /// <summary>
    /// Disposes the HTTP client, and the connections it holds.
    /// </summary>
    public void Dispose() => _http.Dispose();
}
