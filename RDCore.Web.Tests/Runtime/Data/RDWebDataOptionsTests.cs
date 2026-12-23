using Microsoft.Extensions.Configuration;
using RDCore.Web.Runtime.Data;

namespace RDCore.Web.Tests.Runtime.Data;

/// <summary>
/// The databases of the configuration (<see cref="RDWebDataOptions"/>): what each key gives, and what a wrong one says.
/// </summary>
[TestClass]
public sealed class RDWebDataOptionsTests
{
    private const string Password = "pw_Secret7RecognisableZ";

    internal static RDWebDataOptions Options(params (string Key, string Value)[] settings)
        => RDWebDataOptions.Read(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(setting => $"RDWeb:Data:{setting.Key}", setting => (string?)setting.Value))
            .Build()
            .GetSection("RDWeb:Data"));

    [TestMethod]
    public void ADatabase_IsReadWhateverTheCaseOfItsNameAndKeys()
    {
        var databases = Options(("Site:PROVIDER", "postgresql"), ("Site:connectionstring", "Host=db;Database=site"), ("Site:maxrows", "3"),
            ("other:Provider", "PostgreSQL"), ("other:ConnectionString", "Host=db")).Databases;

        var site = databases["SITE"];
        Assert.IsNull(site.Wrong);
        Assert.AreEqual(("Site", "PostgreSQL", 3), (site.Name, site.Provider?.Name, site.MaxRows));
        Assert.AreEqual(10000, databases["other"].MaxRows);
    }

    [TestMethod]
    [DataRow("Provider", "MySQL", DisplayName = "an unknown provider")]
    [DataRow("Provider", "", DisplayName = "no provider")]
    [DataRow("ConnectionString", "", DisplayName = "no connection string")]
    [DataRow("ConnectionString", "Host=db;Nonsense=pw_Secret7RecognisableZ", DisplayName = "an unknown keyword")]
    [DataRow("ConnectionString", "Database=site;Username=user_Secret", DisplayName = "no host")]
    [DataRow("MaxRows", "0", DisplayName = "no rows")]
    [DataRow("MaxRows", "many", DisplayName = "not a number")]
    public void AWrongKey_IsNamed_WithoutTheConnectionString(string key, string value)
    {
        var settings = new Dictionary<string, string>
        {
            ["Provider"] = "PostgreSQL",
            ["ConnectionString"] = $"Host=db_Secret;Username=user_Secret;Password={Password}",
            [key] = value,
        };

        var database = Options([.. settings.Select(setting => ($"site:{setting.Key}", setting.Value))]).Databases["site"];

        Assert.IsNotNull(database.Wrong);
        Assert.Contains($"RDWeb:Data:site:{key}", database.Wrong);
        foreach (var text in new[] { database.Wrong, database.ToString() })
        {
            Assert.DoesNotContain("_Secret", text);
        }
    }

    [TestMethod]
    public void ADatabasePrinted_GivesItsNameAndProviderOnly()
    {
        var database = Options(("site:Provider", "PostgreSQL"), ("site:ConnectionString", $"Host=db;Password={Password}")).Databases["site"];

        Assert.AreEqual("site (PostgreSQL)", database.ToString());
    }
}
