using System.Globalization;
using System.Resources;

namespace RDCore.Web.Runtime;

// the strings of RDWebCallResources.resx, in the language of the user interface (RDWebCallResources.fr.resx for French): the descriptions of the library's
// errors that say what to write, Err.Description. The host's startup error shows a description, and never an error's verbose text.
internal static class RDWebCallResources
{
    private static readonly ResourceManager Strings = new("RDCore.Web.Runtime.RDWebCallResources", typeof(RDWebCallResources).Assembly);

    private static string Get(string name) => Strings.GetString(name, CultureInfo.CurrentUICulture) ?? name;

    // {0}: the class of the object given as the service.
    public static string Service_NotText => Get(nameof(Service_NotText));
}
