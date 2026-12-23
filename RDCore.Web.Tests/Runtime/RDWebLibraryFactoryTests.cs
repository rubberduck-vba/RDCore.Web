using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RDCore.Web.Runtime;

namespace RDCore.Web.Tests.Runtime;

/// <summary>
/// The factory of the RDWeb library (<see cref="RDWebLibraryFactory"/>), as a host that has services makes it, and as one that has none.
/// </summary>
[TestClass]
public sealed class RDWebLibraryFactoryTests
{
    // made as the platform makes a library's factory (ExtensionLibraries): with the host's services, over its configuration.
    private static RDWebLibraryFactory Made(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(setting => setting.Key, setting => (string?)setting.Value))
            .Build();
        using var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddLogging().BuildServiceProvider();
        return (RDWebLibraryFactory)ActivatorUtilities.CreateInstance(services, typeof(RDWebLibraryFactory));
    }

    [TestMethod]
    public void WithTheHostsServices_ItHasTheDatabasesOfTheirConfiguration()
    {
        using var factory = Made(("RDWeb:Data:site:Provider", "PostgreSQL"), ("RDWeb:Data:site:ConnectionString", "Host=db.invalid"));

        Assert.IsNotNull(factory.Databases.Find("site", out var wrong), wrong);
    }

    [TestMethod]
    public void WithTheHostsServices_AWrongKeyDoesNotKeepItFromBeingMade()
    {
        using var factory = Made(("RDWeb:Data:site:Provider", "PostgreSQL"));

        Assert.IsNull(factory.Databases.Find("site", out var wrong));
        Assert.Contains("RDWeb:Data:site:ConnectionString", wrong);
    }

    [TestMethod]
    public void WithNoServices_ItHasNoDatabase()
    {
        using var factory = (RDWebLibraryFactory)Activator.CreateInstance(typeof(RDWebLibraryFactory))!;

        Assert.IsNull(factory.Databases.Find("site", out var wrong));
        Assert.Contains("'site'", wrong);
    }
}
