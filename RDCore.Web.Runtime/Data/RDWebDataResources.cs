using System.Globalization;
using System.Resources;

namespace RDCore.Web.Runtime.Data;

// the strings of RDWebDataResources.resx, in the language of the user interface (RDWebDataResources.fr.resx for French).
internal static class RDWebDataResources
{
    private static readonly ResourceManager Strings = new("RDCore.Web.Runtime.Data.RDWebDataResources", typeof(RDWebDataResources).Assembly);

    private static string Get(string name) => Strings.GetString(name, CultureInfo.CurrentUICulture) ?? name;

    // the description of a DataError, Err.Description.
    public static string DescriptionOf(DataError error) => Get($"DataError_{error}");

    public static string Database_NoProvider => Get(nameof(Database_NoProvider));
    public static string Database_NoConnectionString => Get(nameof(Database_NoConnectionString));
    public static string Database_InvalidConnectionString => Get(nameof(Database_InvalidConnectionString));
    public static string Database_InvalidMaxRows => Get(nameof(Database_InvalidMaxRows));
}
