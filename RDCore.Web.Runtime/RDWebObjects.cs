using RDCore.SDK.Model.Values.Abstract;
using RDCore.SDK.Model.Values.Intrinsic;
using System.Text.Json.Nodes;

namespace RDCore.Web.Runtime;

// the objects of the RDWeb library, each an object of the session of the library's class of its kind (RDWebCallProvider). Each is the class of
// Symbols/RDWeb.json of the same name, and holds what the RD-VBA library's class of that name held.

// an object of the library that keeps a body for the program: the object is made first, and then holds its body (IExtensionRuntime.Hold), which goes
// with it.
internal abstract class RDWebBodied
{
    public VBTypedValue Body { get; set; } = VBEmptyValue.Empty;
}

// Results' response: a status, and the location, detail and body that go with it.
internal sealed class RDWebResult(int statusCode, string location, string detail) : RDWebBodied
{
    public int StatusCode { get; } = statusCode;

    public string Location { get; } = location;

    public string Detail { get; } = detail;
}

// what the host answers for the value an action, a filter or a hook returned: a result's parts, or the value as the body.
internal sealed class RDWebResponse(bool isResult, int statusCode, string location, string detail) : RDWebBodied
{
    public bool IsResult { get; } = isResult;

    public int StatusCode { get; } = statusCode;

    public string Location { get; } = location;

    public string Detail { get; } = detail;
}

// the user a request is made by: no claims, no roles, and not authenticated, when its authentication gave none.
internal sealed class RDWebClaimsUser(bool isAuthenticated, string name, IReadOnlyList<(string Type, string Value)> claims, IReadOnlyList<string> roles)
{
    public static RDWebClaimsUser Anonymous() => new(false, string.Empty, [], []);

    public bool IsAuthenticated { get; } = isAuthenticated;

    public string Name { get; } = name;

    // the value of the first claim of the type, which is case-sensitive; an empty string when there is none.
    public string Claim(string type) => claims.FirstOrDefault(claim => string.Equals(claim.Type, type, StringComparison.Ordinal)).Value ?? string.Empty;

    // one of the user's roles, which the host read as its authentication reads them; case-sensitive.
    public bool IsInRole(string role) => roles.Contains(role, StringComparer.Ordinal);

    // the host's user: a JSON object of isAuthenticated, name, claims, an array of objects of a type and a value, and roles, an array of strings.
    public static RDWebClaimsUser Of(JsonNode? user)
    {
        if (user is not JsonObject values)
        {
            return Anonymous();
        }

        var claims = new List<(string, string)>();
        if (values["claims"] is JsonArray written)
        {
            foreach (var claim in written.OfType<JsonObject>())
            {
                claims.Add((RDWebJson.StringOf(claim, "type"), RDWebJson.StringOf(claim, "value")));
            }
        }

        var roles = new List<string>();
        if (values["roles"] is JsonArray given)
        {
            foreach (var role in given.OfType<JsonValue>())
            {
                if (role.TryGetValue<string>(out var text))
                {
                    roles.Add(text);
                }
            }
        }

        return new RDWebClaimsUser(values["isAuthenticated"] is JsonValue flag && flag.TryGetValue<bool>(out var signedIn) && signedIn,
            RDWebJson.StringOf(values, "name"), claims, roles);
    }
}

// the request a controller is handling: its method, its path, its headers by name in any case, and its user.
internal sealed class RDWebRequestContext(string method, string path, IReadOnlyDictionary<string, string> headers, RDWebClaimsUser user)
{
    public string Method { get; } = method;

    public string Path { get; } = path;

    public RDWebClaimsUser User { get; } = user;

    public string Header(string name) => headers.TryGetValue(name, out var value) ? value : string.Empty;

    // the host's request: a JSON object of method, path, headers (an object of strings by name) and user.
    public static RDWebRequestContext Of(JsonNode? request)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (request is not JsonObject values)
        {
            return new RDWebRequestContext(string.Empty, string.Empty, headers, RDWebClaimsUser.Anonymous());
        }

        if (values["headers"] is JsonObject written)
        {
            foreach (var (name, value) in written)
            {
                headers[name] = RDWebJson.TextOf(value);
            }
        }

        return new RDWebRequestContext(RDWebJson.StringOf(values, "method"), RDWebJson.StringOf(values, "path"), headers,
            RDWebClaimsUser.Of(values["user"]));
    }
}

// the host's configuration, read-only: its values by key in any case.
internal sealed class RDWebConfiguration(IReadOnlyDictionary<string, string> values)
{
    public string? Item(string key) => values.TryGetValue(key, out var value) ? value : null;

    // the host's values: a JSON object of strings by key.
    public static RDWebConfiguration Of(JsonNode? configuration)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (configuration is JsonObject written)
        {
            foreach (var (key, value) in written)
            {
                values[key] = RDWebJson.TextOf(value);
            }
        }

        return new RDWebConfiguration(values);
    }
}

// the services Program.Run registers, each a name, a lifetime and what makes one, the text of a class or a Module.Function, or the class of the
// object given, in the order they were registered. MadeBy is the name the host reads that text or class by: factory, class or instance.
internal sealed class RDWebServiceCollection
{
    public List<(string Name, string Lifetime, string Factory, string MadeBy)> Registrations { get; } = [];
}

// the authentication schemes Program.Run turns on, each a scheme and a name, in the order they were turned on.
internal sealed class RDWebAuthenticationBuilder
{
    public List<(string Scheme, string Name)> Schemes { get; } = [];
}

// the authorization policies Program.Run adds, in the order they were added.
internal sealed class RDWebAuthorizationBuilder
{
    public List<(string Name, string RequiredRole, string RequiredClaim, string ClaimValue, string Scheme)> Policies { get; } = [];
}

// what Program.Run is given: the application's services, authentication, authorization and filters, over the host's configuration.
internal sealed class RDWebApplicationBuilder(RDWebConfiguration configuration)
{
    public RDWebServiceCollection Services { get; } = new();

    public RDWebAuthenticationBuilder Authentication { get; } = new();

    public RDWebAuthorizationBuilder Authorization { get; } = new();

    public RDWebConfiguration Configuration { get; } = configuration;

    public List<string> Filters { get; } = [];

    // the Module.Function that answers a run-time error no controller answered; empty while none is named.
    public string ExceptionHandler { get; set; } = string.Empty;

    // what was recorded, as the host reads it: { services: [{ name, lifetime, factory, class or instance }], authentication: [{ scheme, name }],
    // policies: [{ name, requiredRole, requiredClaim, claimValue, scheme }], filters: [...], exceptionHandler }.
    public string Recorded() => new JsonObject
    {
        ["services"] = new JsonArray([.. Services.Registrations.Select(registration => (JsonNode)new JsonObject
        {
            ["name"] = registration.Name,
            ["lifetime"] = registration.Lifetime,
            [registration.MadeBy] = registration.Factory,
        })]),
        ["authentication"] = new JsonArray([.. Authentication.Schemes.Select(scheme => (JsonNode)new JsonObject
        {
            ["scheme"] = scheme.Scheme,
            ["name"] = scheme.Name,
        })]),
        ["policies"] = new JsonArray([.. Authorization.Policies.Select(policy => (JsonNode)new JsonObject
        {
            ["name"] = policy.Name,
            ["requiredRole"] = policy.RequiredRole,
            ["requiredClaim"] = policy.RequiredClaim,
            ["claimValue"] = policy.ClaimValue,
            ["scheme"] = policy.Scheme,
        })]),
        ["filters"] = new JsonArray([.. Filters.Select(filter => (JsonNode)JsonValue.Create(filter))]),
        ["exceptionHandler"] = ExceptionHandler,
    }.ToJsonString();
}

internal static class RDWebJson
{
    // a member's string; an empty string for a member that is absent, null, or not a string.
    public static string StringOf(JsonObject values, string name)
        => values[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;

    // a value as text: a string as it is, null as an empty string, and any other value as its JSON.
    public static string TextOf(JsonNode? value) => value switch
    {
        null => string.Empty,
        JsonValue written when written.TryGetValue<string>(out var text) => text,
        _ => value.ToJsonString(),
    };

    // the JSON text the host passed; nothing for an empty or unreadable one, which reads as no request or no configuration.
    public static JsonNode? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(text);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
