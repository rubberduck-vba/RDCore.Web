using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;

namespace RDCore.Web.Hosting;

// the site's own response headers, the section RDWeb:ResponseHeaders of the host's configuration: a name and its value each.
internal static class RDWebResponseHeaders
{
    public const string Section = "RDWeb:ResponseHeaders";

    // the characters of a token, which a header's name is (RFC 9110, section 5.6.2).
    private static readonly SearchValues<char> NameCharacters
        = SearchValues.Create("!#$%&'*+-.^_`|~0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");

    // each header that has a value, checked: the server would throw at every request for a name or a value it cannot write. A startup error names the key,
    // and never shows the value.
    public static ImmutableArray<KeyValuePair<string, string>> Read(IConfiguration configuration)
    {
        var headers = ImmutableArray.CreateBuilder<KeyValuePair<string, string>>();
        foreach (var section in configuration.GetSection(Section).GetChildren())
        {
            // a list or an object has no text: its header would silently not be sent.
            if (section.GetChildren().Any())
            {
                throw Refused(RDWebResources.Hosting_HeaderValueInvalid, section);
            }

            if (section.Value is not { Length: > 0 } value)
            {
                continue;
            }

            if (section.Key.Length == 0 || section.Key.AsSpan().ContainsAnyExcept(NameCharacters))
            {
                throw Refused(RDWebResources.Hosting_HeaderNameInvalid, section);
            }

            // set by hand, either makes the server frame a body wrongly, and a proxy take a part of it for the next answer.
            if (section.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
                || section.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                throw Refused(RDWebResources.Hosting_HeaderOfTheServer, section);
            }

            if (value.Any(character => character is not ('\t' or (>= ' ' and <= '~'))))
            {
                throw Refused(RDWebResources.Hosting_HeaderValueInvalid, section);
            }

            headers.Add(new(section.Key, value));
        }

        return headers.ToImmutable();
    }

    // the first step, so that every later one that sets a header of the same name wins.
    public static void Use(IApplicationBuilder app, ImmutableArray<KeyValuePair<string, string>> headers)
    {
        if (headers.IsEmpty)
        {
            return;
        }

        app.Use((context, next) =>
        {
            foreach (var (name, value) in headers)
            {
                context.Response.Headers[name] = value;
            }

            return next(context);
        });
    }

    private static RDWebStartupException Refused(string format, IConfigurationSection section)
        => new(string.Format(CultureInfo.CurrentUICulture, format, section.Path));
}
