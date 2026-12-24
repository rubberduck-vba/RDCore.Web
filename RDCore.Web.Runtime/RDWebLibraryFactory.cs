using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RDCore.SDK.Extensibility.Libraries;
using RDCore.SDK.Runtime.Abstract.Execution;
using RDCore.Web.Runtime.Data;
using RDCore.Web.Runtime.Http;
using System.Text.Json.Nodes;

namespace RDCore.Web.Runtime;

/// <summary>
/// Makes the provider of the RDWeb library's calls in a runtime session: <c>RDWeb.Results</c>, the request's context, the host's
/// configuration, the builder that <c>Program.Run</c> is given, the HTTP client (<c>RDWeb.HttpClient</c>) and the databases (<c>RDWeb.Databases</c>).
/// </summary>
/// <remarks>
/// The factory holds the HTTP client and the databases that every session it makes a provider for uses, and disposing the factory disposes them. RDWeb's
/// host makes one factory for each application, with the options of its configuration; an environment host makes one for its process, with the databases of
/// its configuration, the HTTP client's default options, no credential and an empty <c>RDWeb.Configuration</c>. No factory connects to a database as it is
/// made.
/// </remarks>
public sealed class RDWebLibraryFactory : IExtensionLibraryFactory, IDisposable
{
    private readonly RDWebHttpClient _http;
    private readonly RDWebDatabases _databases;

    /// <summary>
    /// Makes the factory with the HTTP client's default options, no credential, no database, and an empty configuration.
    /// </summary>
    public RDWebLibraryFactory()
        : this(new RDWebHttpOptions())
    {
    }

    /// <summary>
    /// Makes the factory with the options of the HTTP client and the databases, and an empty configuration.
    /// </summary>
    /// <param name="httpOptions">The options of the HTTP client, which the host binds from <c>RDWeb:Http</c>.</param>
    /// <param name="dataOptions">The databases, which the host reads from <c>RDWeb:Data</c>; none when <see langword="null"/>.</param>
    /// <param name="loggers">Makes the logger that says when a database can't be reached; no log when <see langword="null"/>.</param>
    /// <exception cref="ArgumentException">
    /// An HTTP option is out of its range, a credential cannot be sent, or a database has a wrong key: the message names it, never its secret.
    /// </exception>
    public RDWebLibraryFactory(RDWebHttpOptions httpOptions, RDWebDataOptions? dataOptions = null, ILoggerFactory? loggers = null)
        : this(httpOptions, dataOptions, loggers, settings: null)
    {
    }

    // the host's: settings is its configuration, each value a string by its key, read here once.
    internal RDWebLibraryFactory(RDWebHttpOptions httpOptions, RDWebDataOptions? dataOptions, ILoggerFactory? loggers, JsonObject? settings)
        : this(new RDWebHttpClient(httpOptions), new RDWebDatabases(Checked(dataOptions), loggers?.CreateLogger<RDWebDatabases>()), settings)
    {
    }

    /// <summary>
    /// Makes the factory of an environment host, with the databases of the host's configuration, the HTTP client's default options, no credential, and an
    /// empty <c>RDWeb.Configuration</c>.
    /// </summary>
    /// <remarks>
    /// A database with a wrong key is not refused here, so that the library stays usable: the program's call that asks for that database is the one that fails.
    /// </remarks>
    /// <param name="configuration">The host's configuration, whose section <c>RDWeb:Data</c> names the databases.</param>
    [ActivatorUtilitiesConstructor]
    public RDWebLibraryFactory(IConfiguration configuration)
        : this(new RDWebHttpClient(new RDWebHttpOptions()),
            new RDWebDatabases(RDWebDataOptions.Read(configuration.GetSection(RDWebDataOptions.SectionName)), null))
    {
    }

    // the tests' client, over a handler and a clock of their own, and their databases.
    internal RDWebLibraryFactory(RDWebHttpClient http, RDWebDatabases? databases = null, JsonObject? settings = null)
    {
        _http = http;
        _databases = databases ?? new RDWebDatabases(RDWebDataOptions.None, null);
        Configuration = RDWebConfiguration.Of(settings);
    }

    internal RDWebHttpClient Http => _http;

    internal RDWebDatabases Databases => _databases;

    // what every session's RDWeb.Configuration reads: it never changes, so the sessions share it.
    internal RDWebConfiguration Configuration { get; }

    /// <inheritdoc/>
    public IExternalCallProvider Create(IRuntimeSession session, IExtensionRuntime runtime)
        => new RDWebCallProvider(runtime, session, _http, _databases, Configuration);

    /// <summary>
    /// Disposes the HTTP client and the databases, and the connections they hold.
    /// </summary>
    public void Dispose()
    {
        _http.Dispose();
        _databases.Dispose();
    }

    private static RDWebDataOptions Checked(RDWebDataOptions? options)
    {
        var read = options ?? RDWebDataOptions.None;
        return read.Databases.Values.FirstOrDefault(database => database.Wrong is not null) is { Wrong: { } wrong }
            ? throw new ArgumentException(wrong, nameof(options))
            : read;
    }
}
