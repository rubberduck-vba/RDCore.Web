using System.Globalization;
using System.Resources;

namespace RDCore.Web.Runtime.Http;

// the strings of RDWebHttpResources.resx, in the language of the user interface (RDWebHttpResources.fr.resx for French).
internal static class RDWebHttpResources
{
    private static readonly ResourceManager Strings = new("RDCore.Web.Runtime.Http.RDWebHttpResources", typeof(RDWebHttpResources).Assembly);

    private static string Get(string name) => Strings.GetString(name, CultureInfo.CurrentUICulture) ?? name;

    // the description of an HttpError, Err.Description.
    public static string DescriptionOf(HttpError error) => Get($"HttpError_{error}");

    public static string Options_InvalidTimeout => Get(nameof(Options_InvalidTimeout));
    public static string Options_InvalidMaxResponseBytes => Get(nameof(Options_InvalidMaxResponseBytes));
    public static string Credential_NoSecret => Get(nameof(Credential_NoSecret));
    public static string Credential_NoHosts => Get(nameof(Credential_NoHosts));
    public static string Credential_InvalidHost => Get(nameof(Credential_InvalidHost));
    public static string Credential_NoUser => Get(nameof(Credential_NoUser));
    public static string Credential_InvalidHeaderName => Get(nameof(Credential_InvalidHeaderName));
}
