using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;

namespace RDCore.Web.Hosting;

// the kind of an authentication scheme, as its section's Kind and Program.Run's builder name it.
internal enum RDWebAuthenticationKind
{
    OpenIdConnect,
    JwtBearer,
    StripeSignature,
}

// a scheme the host's configuration declares in its section RDWeb:Authentication:<name>: the issuer whose tokens it accepts, for the audiences given, and
// the claim types of its users that RD-VBA reads.
internal sealed record class RDWebScheme(string Name, RDWebAuthenticationKind Kind, string Authority, ImmutableArray<string> Audiences,
    FrozenSet<string> Claims);

// the host's authentication: the schemes its configuration declares, registered before the application is built, since Program.Run runs after it.
internal static class RDWebAuthentication
{
    public const string Section = "RDWeb:Authentication";

    // the claim type of a user's roles, which the handlers read roles from and a policy's role is checked against (Entra's own name).
    public const string RolesClaim = "roles";

    // the claim type of a user's name, as the identity provider writes it.
    public const string NameClaim = "name";

    // the schemes the configuration declares, each checked: a startup error names the key that is missing or wrong.
    public static ImmutableArray<RDWebScheme> Read(IConfiguration configuration)
    {
        var schemes = ImmutableArray.CreateBuilder<RDWebScheme>();
        foreach (var section in configuration.GetSection(Section).GetChildren())
        {
            var written = Required(section, "Kind");
            if (!Enum.TryParse<RDWebAuthenticationKind>(written, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
            {
                throw Refused(RDWebResources.Authentication_KindUnknown, $"{section.Path}:Kind", written);
            }

            // the other kinds need a cookie session and antiforgery, or a signature check, which the host does not have.
            if (kind is not RDWebAuthenticationKind.JwtBearer)
            {
                throw Refused(RDWebResources.Authentication_KindNotServed, section.Key, kind);
            }

            var authority = Required(section, "Authority");
            if (!Uri.TryCreate(authority, UriKind.Absolute, out var issuer) || issuer.Scheme != Uri.UriSchemeHttps)
            {
                throw Refused(RDWebResources.Authentication_AuthorityNotHttps, $"{section.Path}:Authority", authority);
            }

            schemes.Add(new RDWebScheme(section.Key, kind, authority, ListOf(section, "Audiences"),
                ListOf(section, "Claims").ToFrozenSet(StringComparer.Ordinal)));
        }

        return schemes.ToImmutable();
    }

    // the scheme that authenticates every request, and that '@Authorize and a policy that names no scheme require: the only bearer scheme; none for two.
    public static string? DefaultOf(ImmutableArray<RDWebScheme> schemes)
        => schemes.Where(scheme => scheme.Kind is RDWebAuthenticationKind.JwtBearer).Select(scheme => scheme.Name).ToArray() is [var only] ? only : null;

    // each scheme's handler, the default scheme, authorization, and the problem details of a 401 and a 403.
    public static void Register(IServiceCollection services, ImmutableArray<RDWebScheme> schemes)
    {
        var authentication = services.AddAuthentication(options => options.DefaultScheme = DefaultOf(schemes));
        foreach (var scheme in schemes)
        {
            authentication.AddJwtBearer(scheme.Name, options =>
            {
                options.Authority = scheme.Authority;
                options.MapInboundClaims = false;
                options.TokenValidationParameters.ValidAudiences = scheme.Audiences;
                options.TokenValidationParameters.NameClaimType = NameClaim;
                options.TokenValidationParameters.RoleClaimType = RolesClaim;
                // the identity's authentication type is its scheme's name, which the claims RD-VBA reads are allowed by (RDWebRequests.RequestOf).
                options.TokenValidationParameters.AuthenticationType = scheme.Name;
            });
        }

        services.AddAuthorization();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ProblemResults>();
    }

    // a request that fails authentication answers 401, and one that fails its policy 403, each as its schemes answer it, with problem details.
    private sealed class ProblemResults : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _schemes = new();

        public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
        {
            await _schemes.HandleAsync(next, context, policy, authorizeResult);
            if ((authorizeResult.Challenged || authorizeResult.Forbidden) && !context.Response.HasStarted)
            {
                await Results.Problem(statusCode: context.Response.StatusCode).ExecuteAsync(context);
            }
        }
    }

    // a value is required: a startup error names its key.
    private static string Required(IConfigurationSection section, string key)
        => section[key] is { Length: > 0 } value ? value : throw Refused(RDWebResources.Authentication_KeyMissing, $"{section.Path}:{key}", section.Key);

    // a list, written as one value of comma-separated items; it is required.
    private static ImmutableArray<string> ListOf(IConfigurationSection section, string key)
    {
        var items = (section[key] ?? string.Empty).Split(',')
            .Select(item => item.Trim()).Where(item => item.Length > 0).ToImmutableArray();
        return items.Length > 0 ? items : throw Refused(RDWebResources.Authentication_KeyMissing, $"{section.Path}:{key}", section.Key);
    }

    private static RDWebStartupException Refused(string format, params object[] arguments)
        => new(string.Format(CultureInfo.CurrentUICulture, format, arguments));
}
