using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using RDCore.Runtime.Hosting;
using RDCore.SDK.Extensibility.Libraries;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Hosting;
using RDCore.Web.Machines;
using RDCore.Web.Runtime;
using RDCore.Web.Runtime.Data;
using RDCore.Web.Runtime.Http;
using RDCore.Web.Services;
using System.Collections.Immutable;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;

namespace RDCore.Web.Host;

/// <summary>
/// The ASP.NET Core application the host runs, and the program it serves when its configuration names a composition: the program's machines, and the
/// endpoints its controller modules declare.
/// </summary>
public sealed class RDWebHostApplication : IAsyncDisposable
{
    /// <summary>
    /// The configuration key of the composition the host serves, the file <c>rdc compose</c> wrote: <c>--RDWeb:Composition &lt;file&gt;</c> on the command
    /// line. A relative path is relative to the current directory.
    /// </summary>
    public const string CompositionKey = "RDWeb:Composition";

    /// <summary>
    /// The configuration section of the machine pool's options (<see cref="RDWebMachinePoolOptions"/>), such as <c>RDWeb:Pool:MaxMachines</c>.
    /// </summary>
    public const string PoolSection = "RDWeb:Pool";

    /// <summary>
    /// The configuration section of the kept machines' options (<see cref="RDWebKeptMachinesOptions"/>), such as <c>RDWeb:KeptMachines:IdleTimeout</c>.
    /// </summary>
    public const string KeptMachinesSection = "RDWeb:KeptMachines";

    /// <summary>
    /// The configuration key that says whether the host serves the OpenAPI document of its endpoints at <see cref="RDWebOpenApi.DocumentPath"/>: by
    /// default in the Development environment only, and otherwise as it says (<c>--RDWeb:OpenApi true</c>, <c>--RDWeb:OpenApi false</c>).
    /// </summary>
    public const string OpenApiKey = "RDWeb:OpenApi";

    /// <summary>
    /// The configuration key of the proxies whose <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> headers the host believes, besides loopback: IP
    /// addresses, comma-separated.
    /// </summary>
    public const string KnownProxiesKey = "RDWeb:ForwardedHeaders:KnownProxies";

    /// <summary>
    /// The path of the page that shows the OpenAPI document and calls each endpoint from it (Swagger UI), served with the document
    /// (<see cref="OpenApiKey"/>).
    /// </summary>
    public const string SwaggerPath = "/swagger";

    /// <summary>
    /// The configuration section of the HTTP client's options (<see cref="RDWebHttpOptions"/>), such as <c>RDWeb:Http:DefaultTimeoutMs</c>, and its
    /// credentials, each under <c>RDWeb:Http:Credentials:&lt;Name&gt;</c>.
    /// </summary>
    public const string HttpSection = "RDWeb:Http";

    /// <summary>
    /// The configuration section of the databases (<see cref="RDWebDataOptions"/>), each under <c>RDWeb:Data:&lt;Name&gt;</c>.
    /// </summary>
    public const string DataSection = RDWebDataOptions.SectionName;

    // the RDWeb library a composition's projects reference by name, as the host's assembly provides it.
    private static readonly ExtensionLibrary Library
        = ProvidedLibraries.Reflect(typeof(RDWebHostApplication).Assembly).Single(library => library.Name == RDWebLibrary.Name);

    private const string ExtensionName = "RDCore.Web";

    private readonly IComposedProgram? _program;
    private readonly RDWebMachinePool? _pool;
    private readonly RDWebKeptMachines? _kept;
    private readonly RDWebLibraryFactory? _libraries;

    private RDWebHostApplication(WebApplication application, IComposedProgram? program, RDWebMachinePool? pool, RDWebKeptMachines? kept,
        RDWebLibraryFactory? libraries, ImmutableArray<RDWebEndpoint> endpoints)
    {
        Application = application;
        _program = program;
        _pool = pool;
        _kept = kept;
        _libraries = libraries;
        Endpoints = endpoints;
    }

    /// <summary>
    /// The application, built and not started.
    /// </summary>
    public WebApplication Application { get; }

    /// <summary>
    /// The endpoints the application serves: none when its configuration names no composition.
    /// </summary>
    public ImmutableArray<RDWebEndpoint> Endpoints { get; }

    /// <summary>
    /// Builds the application. It serves the files of its web root (<c>wwwroot</c>, or <c>--webroot &lt;folder&gt;</c>), <c>index.html</c> at the root,
    /// and as its section <c>RDWeb:StaticFiles</c> says; every answer has the headers of its section <c>RDWeb:ResponseHeaders</c>.
    /// Its configuration is ASP.NET Core's for its content root, over the <c>appsettings.json</c> beside the host.
    /// When its configuration names a composition (<see cref="CompositionKey"/>), it loads the program, is the external host of its machines
    /// (<see cref="ProgramExternalHost"/>), starts the machine pool and the kept machines with the options of their sections, and maps the endpoints of
    /// the program's controller modules.
    /// </summary>
    /// <param name="options">The options of the application, its command-line arguments and content root among them.</param>
    /// <param name="cancellationToken">Cancels loading the program and starting its pool.</param>
    /// <returns>The application, with what it serves; disposing it disposes the program and its machines.</returns>
    /// <exception cref="RDWebEndpointException">A controller module declares an endpoint that cannot be served.</exception>
    /// <exception cref="RDWebServiceException">A class's <c>'@Service</c> cannot be served, or two classes declare one service name.</exception>
    /// <exception cref="ArgumentException">
    /// An option of the HTTP client or of a database is wrong: the message names it, never a secret or a connection string.
    /// </exception>
    /// <exception cref="RDWebStartupException">
    /// <c>Program.Run</c> did not complete, or a factory, a filter or a service cannot be made with the services there are; an authentication scheme of
    /// the configuration, or the schemes and policies <c>Program.Run</c> names, cannot be served; a known proxy is not an IP address; a header of
    /// <c>RDWeb:ResponseHeaders</c> cannot be sent; <c>RDWeb:StaticFiles:ImmutableFolder</c> is the web root itself; an annotation's arguments do not
    /// match its declaration, the text left over after one names one of RDWeb's, or an <c>'@Authorize</c> is illegal; an action that <c>'@HttpGet</c>
    /// serves has a parameter that no address can give a value to (<see cref="Diagnostics.RDWebDiagnostics.ClassParameterOfGet"/>); or a block of the
    /// program is a <c>Partial</c> module, which RDWeb does not support.
    /// </exception>
    public static Task<RDWebHostApplication> CreateAsync(WebApplicationOptions options, CancellationToken cancellationToken)
        => CreateAsync(options, ComposedProgramFile.LoadAsync, cancellationToken);

    // the loader is the tests' when they give one: a program of their own, which no composition file holds. So are the files of the host's own settings:
    // by default the folder of the host's assembly.
    // configure is the tests' too: their server, and their issuer's keys.
    internal static async Task<RDWebHostApplication> CreateAsync(WebApplicationOptions options,
        Func<string, ComposedProgramOptions, CancellationToken, Task<IComposedProgram>> load, CancellationToken cancellationToken,
        IFileProvider? hostFiles = null, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(options);
        builder.Configuration.Sources.Insert(0, HostSettings(hostFiles ?? new PhysicalFileProvider(AppContext.BaseDirectory)));

        // the schemes are registered before the application is built, from the configuration alone: Program.Run runs once it is built.
        var schemes = RDWebAuthentication.Read(builder.Configuration);
        RDWebAuthentication.Register(builder.Services, schemes);
        var forwarded = ForwardedHeadersOf(builder.Configuration);
        var staticFiles = RDWebStaticFiles.Read(builder.Configuration);
        var headers = RDWebResponseHeaders.Read(builder.Configuration);
        configure?.Invoke(builder);
        var app = builder.Build();

        // the site's headers first, for every answer; then the proxy's scheme and address, then the files, then the user and the endpoint's policy, before any
        // endpoint runs.
        var webRoot = app.Environment.WebRootFileProvider;
        RDWebResponseHeaders.Use(app, headers);
        app.UseForwardedHeaders(forwarded);
        staticFiles.UsePages(app, webRoot);
        app.UseDefaultFiles();
        if (staticFiles.Options() is { } cached)
        {
            app.UseStaticFiles(cached);
        }
        else
        {
            app.UseStaticFiles();
        }

        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        if (app.Configuration[CompositionKey] is not { Length: > 0 } composition)
        {
            staticFiles.UseNotFoundPage(app, webRoot);
            return new RDWebHostApplication(app, null, null, null, null, []);
        }

        // the RDWeb library's provider, the application's own: its HTTP client and its databases have the options of the application's configuration, and
        // every machine's RDWeb.Configuration has the values the configuration has now, as Program.Run's builder has them.
        var settings = ConfigurationOf(app.Configuration);
        RDWebLibraryFactory? libraries = null;
        IComposedProgram? program = null;
        RDWebMachinePool? pool = null;
        try
        {
            libraries = new RDWebLibraryFactory(app.Configuration.GetSection(HttpSection).Get<RDWebHttpOptions>() ?? new(),
                RDWebDataOptions.Read(app.Configuration.GetSection(DataSection)), app.Services.GetService<ILoggerFactory>(), settings);
            program = await load(Path.GetFullPath(composition),
                new ComposedProgramOptions
                {
                    ExternalHost = ProgramExternalHost.Executable,
                    Loggers = app.Services.GetService<ILoggerFactory>(),
                    ExtensionLibraries = [new LoadedExtensionLibrary(ExtensionName, Library, libraries)],
                },
                cancellationToken);
            var endpoints = RDWebEndpointReader.Read(program);
            await RDWebClassParameters.CheckAsync(program, cancellationToken);

            // the services, Program.Run and every endpoint's run come before any machine of the pool, so that a program that cannot be served makes none.
            var modules = RDWebProgramModules.Of(program);
            var services = RDWebServiceReader.Distinct(modules.Select(module => RDWebServiceReader.Read(module.Parse, module.Name, module.Kind))
                .OfType<RDWebService>());
            Dictionary<RDWebEndpoint, RDWebDispatch>? dispatches = null;
            if (RDWebDispatchPlanner.Applies(modules, services, endpoints))
            {
                var configuration = await RDWebStartup.RunAsync(program, modules, settings, cancellationToken);
                var planner = RDWebDispatchPlanner.Create(modules, configuration, services, schemes);
                // ASP.NET Core's authorization reads a policy by its name from the application's options, which nothing reads before it starts.
                var authorization = app.Services.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
                foreach (var (name, policy) in planner.Policies)
                {
                    authorization.AddPolicy(name, policy);
                }

                dispatches = new Dictionary<RDWebEndpoint, RDWebDispatch>(ReferenceEqualityComparer.Instance);
                foreach (var endpoint in endpoints)
                {
                    dispatches[endpoint] = planner.PlanOf(endpoint);
                }
            }
            else if (schemes.FirstOrDefault() is { } unnamed)
            {
                // a program with no Program.Run names no scheme.
                throw new RDWebStartupException(string.Format(CultureInfo.CurrentUICulture, RDWebResources.Startup_SchemeNotNamed, unnamed.Name));
            }

            pool = await RDWebMachinePool.StartAsync(program, app.Configuration.GetSection(PoolSection).Get<RDWebMachinePoolOptions>() ?? new(),
                cancellationToken, logger: app.Services.GetRequiredService<ILogger<RDWebMachinePool>>());
            var kept = new RDWebKeptMachines(program, app.Configuration.GetSection(KeptMachinesSection).Get<RDWebKeptMachinesOptions>() ?? new(),
                logger: app.Services.GetRequiredService<ILogger<RDWebKeptMachines>>());
            RDWebMetrics.Register(app.Services.GetRequiredService<IMeterFactory>(), pool, kept);
            app.MapRDWebEndpoints(endpoints, pool, kept, dispatches);
            if (app.Configuration.GetValue(OpenApiKey, defaultValue: app.Environment.IsDevelopment()))
            {
                MapOpenApi(app, program, Path.GetFileNameWithoutExtension(composition), endpoints, dispatched: dispatches is not null);
            }

            // after the Swagger page, which is a step with no endpoint.
            staticFiles.UseNotFoundPage(app, webRoot);
            return new RDWebHostApplication(app, program, pool, kept, libraries, endpoints);
        }
        catch
        {
            if (pool is not null)
            {
                await pool.DisposeAsync();
            }

            if (program is not null)
            {
                await program.DisposeAsync();
            }

            libraries?.Dispose();
            await app.DisposeAsync();
            throw;
        }
    }

    // the appsettings.json beside the host, wherever it is started from. It is the first source, and each later one wins over it: the appsettings.json of the
    // content root, the folder of the application it serves, is one of them.
    private static JsonConfigurationSource HostSettings(IFileProvider files) => new()
    {
        FileProvider = files,
        Path = "appsettings.json",
        Optional = true,
        ReloadOnChange = true,
    };

    // the forwarded headers of a proxy: its client's address and the scheme it was reached by, believed only from loopback and the known proxies.
    private static ForwardedHeadersOptions ForwardedHeadersOf(IConfiguration configuration)
    {
        var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
        var proxies = (configuration[KnownProxiesKey] ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var written in proxies)
        {
            options.KnownProxies.Add(IPAddress.TryParse(written, out var address) ? address
                : throw new RDWebStartupException(
                    string.Format(CultureInfo.CurrentUICulture, RDWebResources.Hosting_KnownProxyInvalid, KnownProxiesKey, written)));
        }

        return options;
    }

    // the host's configuration as RD-VBA reads it, from Program.Run's builder and from a parameter As RDWeb.Configuration: each key that
    // has a value, with its value, as a string.
    private static JsonObject ConfigurationOf(IConfiguration configuration)
    {
        var values = new JsonObject();
        foreach (var (key, value) in configuration.AsEnumerable())
        {
            if (value is not null)
            {
                values[key] = value;
            }
        }

        return values;
    }

    // the document is made at its first request, which reads the program's symbols once (IComposedProgram.JsonSchemasAsync), and served from then on: one
    // that failed is made again at the next request. The Swagger UI page reads it by a path relative to its own, which holds under a path base.
    private static void MapOpenApi(WebApplication app, IComposedProgram program, string title, ImmutableArray<RDWebEndpoint> endpoints, bool dispatched)
    {
        app.UseSwaggerUI(page =>
        {
            page.RoutePrefix = SwaggerPath.TrimStart('/');
            page.DocumentTitle = title;
            page.SwaggerEndpoint($"..{RDWebOpenApi.DocumentPath}", title);
        });

        var gate = new object();
        Task<string>? document = null;
        app.MapGet(RDWebOpenApi.DocumentPath, async () =>
        {
            Task<string> made;
            lock (gate)
            {
                if (document is null or { IsFaulted: true } or { IsCanceled: true })
                {
                    document = MakeAsync();
                }

                made = document;
            }

            return Results.Text(await made, "application/json; charset=utf-8");
        });

        async Task<string> MakeAsync() => RDWebOpenApi.DocumentOf(title, endpoints,
            await program.JsonSchemasAsync(RDWebOpenApi.SchemaPrefix, CancellationToken.None), dispatched).ToJsonString();
    }

    /// <summary>
    /// Disposes the application, then the kept machines and the pool, then the program, then the RDWeb library's HTTP client and databases.
    /// </summary>
    /// <returns>A task that completes once everything is disposed.</returns>
    public async ValueTask DisposeAsync()
    {
        await Application.DisposeAsync();
        if (_kept is not null)
        {
            await _kept.DisposeAsync();
        }

        if (_pool is not null)
        {
            await _pool.DisposeAsync();
        }

        if (_program is not null)
        {
            await _program.DisposeAsync();
        }

        _libraries?.Dispose();
    }
}
