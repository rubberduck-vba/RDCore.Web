using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RDCore.SDK.Client;
using RDCore.SDK.Extensibility;
using RDCore.SDK.Extensibility.Diagnostics;
using RDCore.SDK.Server;
using RDCore.SDK.Server.Configuration;
using RDCore.SDK.Server.Services;
using RDCore.SDK.Server.Services.States;
using RDCore.Web.Diagnostics;

namespace RDCore.Web.Host;

// RDCore.Web.Host as the platform starts it (SdkCommandLine.IsServerLaunch): the RDWeb extension, over the pipe the platform names.
internal sealed class RDWebExtensionHost() : RDCorePlatformServerHost<RDWebExtensionApp>();

// the RDWeb extension: a diagnostics provider of the RDW codes, which runs RDWeb's analyzers on each document the language server pushes down.
internal sealed class RDWebExtensionApp(
    IOptions<SdkAppOptions> options,
    IServerStateProvider serverStateProvider,
    IHealthCheckService<RDWebExtensionApp> healthCheckService,
    ILanguageServerProtocolTransportLayer transportLayer,
    ILogger<RDWebExtensionApp> logger)
    : RDCoreExtensionServerApp(options, serverStateProvider, healthCheckService, transportLayer, logger)
{
    // every analyzer of RDCore.Web: of a module, and of every module of a project at once.
    internal static IReadOnlyList<IModuleAnalyzer> ModuleAnalyzers { get; } = [
        new ImplicitBodyBindingAnalyzer(), new SeveralBodyParametersAnalyzer(), new MemberNotRoundTrippedAnalyzer(),
        new NonObjectFactoryParameterAnalyzer(), new StatusCodeOutOfRangeAnalyzer(), new MalformedKeptMachineKeyAnalyzer(),
        new IllegalAuthorizeAnalyzer(), new ClassParameterOfGetAnalyzer(),
    ];

    internal static IReadOnlyList<IProjectModulesAnalyzer> ProjectModulesAnalyzers { get; } = [
        new IllegalAuthorizeInFileOfBlocksAnalyzer(), new ServiceRegistrationAnalyzer(),
    ];

    protected override IReadOnlyList<IModuleAnalyzer> Analyzers => ModuleAnalyzers;

    protected override void ConfigureHandlers(IRDCoreLSPHandlerConfigurationBuilder builder)
    {
        base.ConfigureHandlers(builder);
        builder.WithHandler<ProjectModulesAnalyzerDiagnosticsHandler>();
    }

    protected override void ConfigureServices(IServiceCollection services)
    {
        base.ConfigureServices(services);
        foreach (var analyzer in ProjectModulesAnalyzers)
        {
            services.AddSingleton(analyzer);
        }
    }
}
