using RDCore.SDK.Extensibility.Libraries;
using RDCore.SDK.Model.Symbols.Abstract;
using RDCore.SDK.Model.Types;
using RDCore.SDK.Model.Values;
using RDCore.SDK.Model.Values.Abstract;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.SDK.Runtime.Abstract.Execution;
using RDCore.SDK.Runtime.Libraries;
using RDCore.SDK.Runtime.Shared;

namespace RDCore.Web.Runtime;

/// <summary>
/// Runs the calls of the RDWeb library in one runtime session: its modules <c>Results</c>, <c>Requests</c> and <c>Startup</c>, and the members of the
/// objects they make, each one an object of the library's class of its kind (<see cref="IExtensionRuntime.Wrap"/>).
/// </summary>
/// <remarks>
/// A value an object keeps for the program, such as a result's body, is held for that object (<see cref="IExtensionRuntime.Hold"/>), and goes with it.
/// </remarks>
internal sealed class RDWebCallProvider(IExtensionRuntime runtime) : IExternalCallProvider
{
    internal const string Library = "RDWeb";

    private const int LeastStatusCode = 100;
    private const int GreatestStatusCode = 599;

    public bool CanDispatch(ExternalCallRequest request)
        => !request.IsCreation && request.Obtains is null
            && LibrarySymbolReader.TryParseExternalTarget(request.Member.GetProperty(SymbolProperties.ExternalTarget), out var target)
            && target.Is(Library);

    public RuntimeSemanticsEvaluationResult Dispatch(ExternalCallRequest request, IRuntimeSymbolResolver resolver)
    {
        var call = new ExtensionCall(request, resolver, runtime);
        if (call.Target is not { } target)
        {
            return call.NotSupported();
        }

        var member = target.Member.ToUpperInvariant();
        return target.Owner.ToUpperInvariant() switch
        {
            "RESULTS" => ResultsMember(call, member),
            "REQUESTS" => RequestsMember(call, member),
            "STARTUP" => StartupMember(call, member),
            _ => ObjectMember(call, member),
        };
    }

    // Results: Ok, Created, NoContent, BadRequest, Forbid, NotFound, Status and Redirect.
    private RuntimeSemanticsEvaluationResult ResultsMember(ExtensionCall call, string member)
    {
        switch (member)
        {
            case "OK":
                return Made(200, string.Empty, string.Empty, call.Value(0));
            case "CREATED":
                return String(call, 0) is { Length: > 0 } location
                    ? Made(201, location, string.Empty, call.Value(1))
                    : call.InvalidArgument("the location is empty");
            case "NOCONTENT":
                return Made(204, string.Empty, string.Empty, null);
            case "BADREQUEST":
                return Made(400, string.Empty, String(call, 0), null);
            case "FORBID":
                return Made(403, string.Empty, string.Empty, null);
            case "NOTFOUND":
                return Made(404, string.Empty, string.Empty, null);
            case "REDIRECT":
                return String(call, 0) is { Length: > 0 } url
                    ? Made(302, url, string.Empty, null)
                    : call.InvalidArgument("the url is empty");
            case "STATUS":
                var coerced = call.Coerce(0, VBLongType.TypeInfo);
                if (coerced is not { IsSuccess: true, Result: VBLongValue { Value: var code } })
                {
                    return coerced ?? call.InvalidArgument("the code is missing");
                }

                if (code is < LeastStatusCode or > GreatestStatusCode)
                {
                    return call.InvalidArgument($"{code} is not an HTTP status code");
                }

                // the message of a 4xx or a 5xx is its problem details' detail, and that of any other status its body, when there is one.
                var message = String(call, 1);
                return code >= 400
                    ? Made(code, string.Empty, message, null)
                    : Made(code, string.Empty, string.Empty, message.Length == 0 ? null : new VBStringValue(message));
            default:
                return call.NotSupported();
        }
    }

    // Requests: the request's context, from the host's request, and the response of the value an action, a filter or a hook returned.
    private RuntimeSemanticsEvaluationResult RequestsMember(ExtensionCall call, string member)
    {
        switch (member)
        {
            case "CONTEXTOF":
                return Object(RDWebRequestContext.Of(RDWebJson.Parse(String(call, 0))));
            case "RESPONSEOF":
                return call.TryHandle<RDWebResult>(0, out var result)
                    ? Kept(new RDWebResponse(true, result.StatusCode, result.Location, result.Detail), result.Body)
                    : Kept(new RDWebResponse(false, 0, string.Empty, string.Empty), call.Value(0));
            default:
                return call.NotSupported();
        }
    }

    // Startup: the builder Program.Run is given, over the host's configuration, and what it recorded with it.
    private RuntimeSemanticsEvaluationResult StartupMember(ExtensionCall call, string member)
    {
        switch (member)
        {
            case "CREATEBUILDER":
                return Object(new RDWebApplicationBuilder(RDWebConfiguration.Of(RDWebJson.Parse(String(call, 0)))));
            case "RECORDED":
                return call.TryHandle<RDWebApplicationBuilder>(0, out var builder)
                    ? Success(new VBStringValue(builder.Recorded()))
                    : call.InvalidArgument("the builder is not one Startup.CreateBuilder made");
            default:
                return call.NotSupported();
        }
    }

    // a member of an object of the library's: the receiver is the first argument, and the member's own arguments follow it.
    private RuntimeSemanticsEvaluationResult ObjectMember(ExtensionCall call, string member)
    {
        if (call.Receiver is not { } receiver || !runtime.TryUnwrap<object>(receiver, out var handle))
        {
            return call.NotSupported();
        }

        return (handle, member) switch
        {
            (RDWebResult result, "STATUSCODE") => Success(new VBLongValue(result.StatusCode)),
            (RDWebResult result, "LOCATION") => Success(new VBStringValue(result.Location)),
            (RDWebResult result, "DETAIL") => Success(new VBStringValue(result.Detail)),
            (RDWebResult result, "BODY") => Success(result.Body),

            (RDWebResponse response, "ISRESULT") => Success(response.IsResult ? VBBooleanValue.True : VBBooleanValue.False),
            (RDWebResponse response, "STATUSCODE") => Success(new VBLongValue(response.StatusCode)),
            (RDWebResponse response, "LOCATION") => Success(new VBStringValue(response.Location)),
            (RDWebResponse response, "DETAIL") => Success(new VBStringValue(response.Detail)),
            (RDWebResponse response, "BODY") => Success(response.Body),

            (RDWebRequestContext context, "METHOD") => Success(new VBStringValue(context.Method)),
            (RDWebRequestContext context, "PATH") => Success(new VBStringValue(context.Path)),
            (RDWebRequestContext context, "USER") => Object(context.User),
            (RDWebRequestContext context, "HEADER") => Success(new VBStringValue(context.Header(String(call, 1)))),

            (RDWebClaimsUser user, "ISAUTHENTICATED") => Success(user.IsAuthenticated ? VBBooleanValue.True : VBBooleanValue.False),
            (RDWebClaimsUser user, "NAME") => Success(new VBStringValue(user.Name)),
            (RDWebClaimsUser user, "CLAIM") => Success(new VBStringValue(user.Claim(String(call, 1)))),
            (RDWebClaimsUser user, "ISINROLE") => Success(user.IsInRole(String(call, 1)) ? VBBooleanValue.True : VBBooleanValue.False),

            (RDWebConfiguration configuration, "ITEM") => Success(configuration.Item(String(call, 1)) is { } value
                ? new VBStringValue(value)
                : VBEmptyValue.Empty),

            (RDWebApplicationBuilder builder, "SERVICES") => Object(builder.Services),
            (RDWebApplicationBuilder builder, "AUTHENTICATION") => Object(builder.Authentication),
            (RDWebApplicationBuilder builder, "AUTHORIZATION") => Object(builder.Authorization),
            (RDWebApplicationBuilder builder, "CONFIGURATION") => Object(builder.Configuration),
            (RDWebApplicationBuilder builder, "USEFILTER") => Recorded(call, String(call, 1), builder.Filters.Add),

            (RDWebServiceCollection services, "ADDTRANSIENT") => Registered(call, services, "Transient"),
            (RDWebServiceCollection services, "ADDSCOPED") => Registered(call, services, "Scoped"),
            (RDWebServiceCollection services, "ADDSINGLETON") => Registered(call, services, "Singleton"),

            (RDWebAuthenticationBuilder authentication, "OPENIDCONNECT")
                => Recorded(call, String(call, 1), name => authentication.Schemes.Add(("OpenIdConnect", name))),
            (RDWebAuthenticationBuilder authentication, "JWTBEARER")
                => Recorded(call, String(call, 1), name => authentication.Schemes.Add(("JwtBearer", name))),

            (RDWebAuthorizationBuilder authorization, "ADDPOLICY") => Policy(call, authorization),

            _ => call.NotSupported(),
        };
    }

    // a service is a name, the type a parameter declares, and a factory, a Module.Function: both are required.
    private static RuntimeSemanticsEvaluationResult Registered(ExtensionCall call, RDWebServiceCollection services, string lifetime)
    {
        var (name, factory) = (String(call, 1), String(call, 2));
        if (name.Length == 0 || factory.Length == 0)
        {
            return call.InvalidArgument("a service needs a name and a factory");
        }

        services.Registrations.Add((name, lifetime, factory));
        return Success(VBVoidValue.Void);
    }

    // a policy is met by a role, a claim, or a claim of a value, of a user its scheme signs in: a name, and a role, a claim or a scheme, are required, and
    // a value is a claim's.
    private static RuntimeSemanticsEvaluationResult Policy(ExtensionCall call, RDWebAuthorizationBuilder authorization)
    {
        var (name, role, claim, value, scheme) = (String(call, 1), String(call, 2), String(call, 3), String(call, 4), String(call, 5));
        if (name.Length == 0 || (role.Length == 0 && claim.Length == 0 && scheme.Length == 0) || (value.Length != 0 && claim.Length == 0))
        {
            return call.InvalidArgument("a policy needs a name, and a role, a claim or a scheme; a claim value needs its claim");
        }

        authorization.Policies.Add((name, role, claim, value, scheme));
        return Success(VBVoidValue.Void);
    }

    // a name the call records, which is required.
    private static RuntimeSemanticsEvaluationResult Recorded(ExtensionCall call, string name, Action<string> record)
    {
        if (name.Length == 0)
        {
            return call.InvalidArgument("the name is empty");
        }

        record(name);
        return Success(VBVoidValue.Void);
    }

    private RuntimeSemanticsEvaluationResult Made(int statusCode, string location, string detail, VBTypedValue? body)
        => Kept(new RDWebResult(statusCode, location, detail), body);

    // an object that keeps a body: the object is made first, and then holds its body.
    private RuntimeSemanticsEvaluationResult Kept(RDWebBodied bodied, VBTypedValue? body)
    {
        var made = runtime.Wrap(bodied, ClassOf(bodied));
        bodied.Body = body is null ? VBEmptyValue.Empty : runtime.Hold(bodied, body);
        return Success(made);
    }

    private RuntimeSemanticsEvaluationResult Object(object handle) => Success(runtime.Wrap(handle, ClassOf(handle)));

    // the library's class of each kind of object it makes (Symbols/RDWeb.json).
    private static string ClassOf(object handle) => handle switch
    {
        RDWebResult => "Result",
        RDWebResponse => "Response",
        RDWebRequestContext => "RequestContext",
        RDWebClaimsUser => "ClaimsUser",
        RDWebConfiguration => "Configuration",
        RDWebApplicationBuilder => "WebApplicationBuilder",
        RDWebServiceCollection => "ServiceCollection",
        RDWebAuthenticationBuilder => "AuthenticationBuilder",
        RDWebAuthorizationBuilder => "AuthorizationBuilder",
        _ => throw new ArgumentException($"The RDWeb library makes no object of a {handle.GetType().Name}.", nameof(handle)),
    };

    // an argument let-coerced to a String; an empty string for one that is omitted or does not coerce.
    private static string String(ExtensionCall call, int position)
        => call.Coerce(position, VBStringType.TypeInfo) is { IsSuccess: true, Result: VBStringValue text } ? text.Value : string.Empty;

    private static RuntimeSemanticsEvaluationResult Success(VBTypedValue value) => RuntimeSemanticsEvaluationResult.Success(value);
}
