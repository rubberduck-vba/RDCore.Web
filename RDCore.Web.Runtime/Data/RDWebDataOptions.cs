using Microsoft.Extensions.Configuration;
using System.Globalization;

namespace RDCore.Web.Runtime.Data;

/// <summary>
/// The databases of the host's configuration section <c>RDWeb:Data</c>, by name (<c>RDWeb:Data:&lt;Name&gt;</c>), in any case.
/// </summary>
/// <remarks>
/// Each database has the keys <c>Provider</c> (<c>PostgreSQL</c>), <c>ConnectionString</c>, and <c>MaxRows</c>, the most rows a command may return: 10000
/// unless set, and 1 or more.
/// </remarks>
public sealed class RDWebDataOptions
{
    /// <summary>
    /// The configuration section of the databases, <c>RDWeb:Data</c>.
    /// </summary>
    public const string SectionName = "RDWeb:Data";

    // a host with no database.
    internal static RDWebDataOptions None { get; } = new([]);

    private RDWebDataOptions(Dictionary<string, RDWebDatabaseOptions> databases) => Databases = databases;

    internal IReadOnlyDictionary<string, RDWebDatabaseOptions> Databases { get; }

    /// <summary>
    /// Reads the databases of a configuration section. A database with a wrong key is read too, and says which key is wrong where it is used.
    /// </summary>
    /// <param name="section">The section <c>RDWeb:Data</c>: one child for each database.</param>
    /// <returns>The databases the section has, none for a section that does not exist.</returns>
    public static RDWebDataOptions Read(IConfiguration section)
        => new(section.GetChildren().ToDictionary(child => child.Key, RDWebDatabaseOptions.Read, StringComparer.OrdinalIgnoreCase));
}

// one database as configured. Wrong says which key is wrong, without its value; null for a database that can be used. Its connection string is the
// provider's, with the settings it forces.
internal sealed class RDWebDatabaseOptions
{
    private const int DefaultMaxRows = 10000;

    public required string Name { get; init; }

    public RDWebDataProvider? Provider { get; private init; }

    public string ConnectionString { get; private init; } = string.Empty;

    public int MaxRows { get; private init; } = DefaultMaxRows;

    public string? Wrong { get; private init; }

    public static RDWebDatabaseOptions Read(IConfigurationSection database)
    {
        var name = database.Key;
        RDWebDataProvider.ByName.TryGetValue(database["Provider"] ?? string.Empty, out var provider);
        if (provider is null)
        {
            return Refused(name, null, RDWebDataResources.Database_NoProvider);
        }

        if (database["ConnectionString"] is not { Length: > 0 } configured)
        {
            return Refused(name, provider, RDWebDataResources.Database_NoConnectionString);
        }

        if (provider.Settings(configured) is not { } connectionString)
        {
            return Refused(name, provider, RDWebDataResources.Database_InvalidConnectionString);
        }

        var maxRows = DefaultMaxRows;
        if (database["MaxRows"] is { } written
            && (!int.TryParse(written, NumberStyles.Integer, CultureInfo.InvariantCulture, out maxRows) || maxRows < 1))
        {
            return Refused(name, provider, RDWebDataResources.Database_InvalidMaxRows);
        }

        return new() { Name = name, Provider = provider, ConnectionString = connectionString, MaxRows = maxRows };
    }

    private static RDWebDatabaseOptions Refused(string name, RDWebDataProvider? provider, string format)
        => new() { Name = name, Provider = provider, Wrong = string.Format(CultureInfo.CurrentCulture, format, name) };

    // never the connection string.
    public override string ToString() => $"{Name} ({Provider?.Name})";
}
