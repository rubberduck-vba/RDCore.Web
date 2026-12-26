using System.Globalization;
using System.Resources;

namespace RDCore.Web.Runtime;

// the strings of RDWebCallResources.resx, in the language of the user interface (RDWebCallResources.fr.resx for French): the descriptions of the library's
// errors that say what to write, Err.Description. The host's startup error shows a description, and never an error's verbose text.
internal static class RDWebCallResources
{
    private static readonly ResourceManager Strings = new("RDCore.Web.Runtime.RDWebCallResources", typeof(RDWebCallResources).Assembly);

    private static string Get(string name) => Strings.GetString(name, CultureInfo.CurrentUICulture) ?? name;

    // {0}: the member that refuses, UseExceptionHandler.
    public static string Handler_Named => Get(nameof(Handler_Named));

    // {0}: the member that refuses, such as AddScoped or UseFilter.
    public static string Name_Empty => Get(nameof(Name_Empty));

    // {0}: the policy's name.
    public static string Policy_Incomplete => Get(nameof(Policy_Incomplete));

    // {0}: the member that refuses. {1}: the service's name.
    public static string Service_NoFactory => Get(nameof(Service_NoFactory));

    // {0}: the class of the object given as the service.
    public static string Service_NotText => Get(nameof(Service_NotText));

    // {0}: the member that refuses. {1}: the service's name. {2}: the class of the object given as the factory.
    public static string Service_ObjectFactory => Get(nameof(Service_ObjectFactory));
}
