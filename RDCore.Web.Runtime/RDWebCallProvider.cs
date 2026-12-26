using RDCore.SDK.Extensibility.Libraries;
using RDCore.SDK.Model.Symbols;
using RDCore.SDK.Model.Symbols.Abstract;
using RDCore.SDK.Model.Types;
using RDCore.SDK.Model.Values;
using RDCore.SDK.Model.Values.Abstract;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.SDK.Model.Values.Runtime;
using RDCore.SDK.Runtime;
using RDCore.SDK.Runtime.Abstract.Execution;
using RDCore.SDK.Runtime.Libraries;
using RDCore.SDK.Runtime.Shared;
using RDCore.Web.Runtime.Data;
using RDCore.Web.Runtime.Http;
using System.Globalization;
using System.Text.Json.Nodes;

namespace RDCore.Web.Runtime;

/// <summary>
/// Runs the calls of the RDWeb library in one runtime session: its modules <c>Results</c>, <c>Requests</c>, <c>Startup</c>, <c>HttpClient</c> and
/// <c>Databases</c>, and the members of the objects they make, each one an object of the library's class of its kind (<see cref="IExtensionRuntime.Wrap"/>).
/// </summary>
/// <remarks>
/// A value an object keeps for the program, such as a result's body, is held for that object (<see cref="IExtensionRuntime.Hold"/>), and goes with it.
/// <c>HttpClient.Send</c> calls out through the factory's client (<see cref="RDWebHttpClient"/>), which the session shares with every other, as
/// <c>Database.Execute</c> does through the factory's databases (<see cref="RDWebDatabases"/>).
/// </remarks>
internal sealed class RDWebCallProvider(IExtensionRuntime runtime, IRuntimeSession session, RDWebHttpClient http, RDWebDatabases databases,
    RDWebConfiguration hostConfiguration)
    : IExternalCallProvider
{
    internal const string Library = "RDWeb";

    private const string Singleton = "Singleton";

    // VBA's error 18, User interrupt occurred: what a call that the run's cancellation ends returns, with the session's break requested, so that no
    // handler runs.
    private const int UserInterrupt = 18;

    // VBA's error 5, Invalid procedure call or argument, for an error whose description says what to write.
    private const int InvalidProcedureCallOrArgument = 5;

    // VBA's error 9, Subscript out of range: a row the rows do not have.
    private const int SubscriptOutOfRange = 9;

    private const int LeastStatusCode = 100;
    private const int GreatestStatusCode = 599;

    public bool CanDispatch(ExternalCallRequest request)
        => !request.IsCreation && request.Obtains is null
            && LibrarySymbolReader.TryParseExternalTarget(request.Member.GetProperty(SymbolProperties.ExternalTarget), out var target)
            && target.Is(Library);

    // HttpClient.Send and Database.Execute reach a server over the network; every other member of the library stays in the session. The member alone decides it.
    public ExecutionCategory CategoryOf(ExternalCallRequest request)
        => LibrarySymbolReader.TryParseExternalTarget(request.Member.GetProperty(SymbolProperties.ExternalTarget), out var target)
            && (target.Owner.ToUpperInvariant(), target.Member.ToUpperInvariant()) is ("HTTPCLIENT", "SEND") or ("DATABASE", "EXECUTE")
                ? ExecutionCategory.Network
                : ExecutionCategory.Workspace;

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
            "HTTPCLIENT" => HttpClientMember(call, member),
            "DATABASES" => DatabasesMember(call, member),
            _ => ObjectMember(call, member, target.Kind),
        };
    }

    // HttpClient: CreateRequest, Send and UrlEncode.
    private RuntimeSemanticsEvaluationResult HttpClientMember(ExtensionCall call, string member)
    {
        switch (member)
        {
            case "CREATEREQUEST":
                return http.Create(String(call, 0), String(call, 1), String(call, 2), out var number, out var detail) is { } made
                    ? Object(made)
                    : number == 5 ? call.InvalidArgument(detail) : runtime.Error(number, call.Request.CallSite, $"{call.Request.Describe()}: {detail}");
            case "SEND":
                return call.TryHandle<RDWebHttpRequest>(0, out var request)
                    ? Sent(call, http.Send(request, call.Request.Cancellation))
                    : call.InvalidArgument("the request is not one HttpClient.CreateRequest made");
            case "URLENCODE":
                return Success(new VBStringValue(RDWebHttpSyntax.UrlEncode(String(call, 0))));
            default:
                return call.NotSupported();
        }
    }

    // Databases: Item, the database of that name. It connects to nothing.
    private RuntimeSemanticsEvaluationResult DatabasesMember(ExtensionCall call, string member)
    {
        if (member != "ITEM")
        {
            return call.NotSupported();
        }

        return databases.Find(String(call, 0), out var wrong) is { } database ? Object(database) : call.InvalidArgument(wrong);
    }

    // the parameters are read before anything connects, as RDJson reads an object: that can run the program's own Property Gets, and an error is given as it
    // is. An argument left out, or Nothing, gives no name a value.
    private RuntimeSemanticsEvaluationResult Execute(ExtensionCall call, RDWebDatabase database)
    {
        JsonNode? parameters = null;
        if (call.Value(2) is { } given && runtime.Json.ToJson(given, typedLeaves: true, call.Request.CallSite, out parameters) is { } error)
        {
            return RuntimeSemanticsEvaluationResult.Error(error);
        }

        return Executed(call, database, database.Execute(String(call, 1), parameters, call.Request.Cancellation));
    }

    // the rows; a failed command's DataError, with its description; a call that isn't sent, or a column or a value that isn't read, as its own error; and for
    // the run's cancellation, a break.
    private RuntimeSemanticsEvaluationResult Executed(ExtensionCall call, RDWebDatabase database, RDWebDataOutcome outcome)
    {
        if (outcome.Rows is { } rows)
        {
            return Object(rows);
        }

        if (outcome.IsCancelled)
        {
            return Interrupted(call);
        }

        if (outcome.Error is { } error)
        {
            return runtime.Error((int)error, RDWebDataResources.DescriptionOf(error), Library, call.Request.CallSite, outcome.Verbose);
        }

        return runtime.Error(outcome.Number, call.Request.CallSite, $"{database.Name}: {outcome.Detail}");
    }

    // a row by its number, from 1.
    private RuntimeSemanticsEvaluationResult RowAt(ExtensionCall call, RDWebRows rows)
    {
        var coerced = call.Coerce(1, VBLongType.TypeInfo);
        if (coerced is not { IsSuccess: true, Result: VBLongValue { Value: var index } })
        {
            return coerced ?? call.InvalidArgument("the index is missing");
        }

        return index >= 1 && index <= rows.Count
            ? Object(new RDWebRow(rows, index - 1))
            : runtime.Error(SubscriptOutOfRange, call.Request.CallSite, $"there is no row {index}: there are {rows.Count}");
    }

    // a column's value, as RD-VBA reads the JSON value of it.
    private RuntimeSemanticsEvaluationResult ColumnOf(ExtensionCall call, RDWebRow row)
    {
        var column = String(call, 1);
        return row.Rows.TryGet(row.Index, column, out var value)
            ? runtime.Json.FromJson(value, VBVariantType.TypeInfo, call.Request.CallSite)
            : call.InvalidArgument($"the rows have no column '{column}'");
    }

    // the run's cancellation ends the call as a break, which no handler sees.
    private RuntimeSemanticsEvaluationResult Interrupted(ExtensionCall call)
    {
        session.Halt.Request(RuntimeHaltKind.Break, call.Request.CallSite);
        return runtime.Error(UserInterrupt, call.Request.CallSite, call.Request.Describe());
    }

    // the response; a failed exchange's HttpError, with its description; and for the run's cancellation, a break, which no handler sees.
    private RuntimeSemanticsEvaluationResult Sent(ExtensionCall call, RDWebHttpOutcome outcome)
    {
        if (outcome.Response is { } response)
        {
            return Object(response);
        }

        if (outcome.IsCancelled)
        {
            return Interrupted(call);
        }

        var error = outcome.Error!.Value;
        return runtime.Error((int)error, RDWebHttpResources.DescriptionOf(error), Library, call.Request.CallSite, outcome.Verbose);
    }

    // a request's timeout, in milliseconds: 0 or more, 0 for the run's deadline alone.
    private static RuntimeSemanticsEvaluationResult Timeout(ExtensionCall call, RDWebHttpRequest request)
    {
        var coerced = call.Coerce(1, VBLongType.TypeInfo);
        if (coerced is not { IsSuccess: true, Result: VBLongValue { Value: var milliseconds } })
        {
            return coerced ?? call.InvalidArgument("the timeout is missing");
        }

        if (milliseconds < 0)
        {
            return call.InvalidArgument($"{milliseconds} is not a timeout: it is 0 or more milliseconds");
        }

        request.TimeoutMs = milliseconds;
        return Success(VBVoidValue.Void);
    }

    // a member of a request that sets something: nothing when it is set, error 5 with what is wrong otherwise.
    private static RuntimeSemanticsEvaluationResult Set(ExtensionCall call, string? wrong)
        => wrong is null ? Success(VBVoidValue.Void) : call.InvalidArgument(wrong);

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

    // Requests: the request's context, from the host's request, the host's configuration, which the factory holds, and the response of the value an
    // action, a filter or a hook returned.
    private RuntimeSemanticsEvaluationResult RequestsMember(ExtensionCall call, string member)
    {
        switch (member)
        {
            case "CONTEXTOF":
                return Object(RDWebRequestContext.Of(RDWebJson.Parse(String(call, 0))));
            case "HOSTCONFIGURATION":
                return Object(hostConfiguration);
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
    private RuntimeSemanticsEvaluationResult ObjectMember(ExtensionCall call, string member, MemberKind kind)
    {
        if (call.Receiver is not { } receiver || !runtime.TryUnwrap<object>(receiver, out var handle))
        {
            return call.NotSupported();
        }

        return (handle, member) switch
        {
            (RDWebDatabase database, "PROVIDER") => Success(new VBStringValue(database.Provider)),
            (RDWebDatabase database, "EXECUTE") => Execute(call, database),

            (RDWebRows rows, "COUNT") => Success(new VBLongValue(rows.Count)),
            (RDWebRows rows, "AFFECTED") => Success(new VBLongValue(rows.Affected)),
            (RDWebRows rows, "ITEM") => RowAt(call, rows),
            (RDWebRow row, "ITEM") => ColumnOf(call, row),

            (RDWebHttpRequest request, "METHOD") => Success(new VBStringValue(request.Method)),
            (RDWebHttpRequest request, "URL") => Success(new VBStringValue(request.Url)),
            (RDWebHttpRequest request, "TIMEOUT") => kind == MemberKind.PropertyLet
                ? Timeout(call, request)
                : Success(new VBLongValue(request.TimeoutMs)),
            (RDWebHttpRequest request, "SETHEADER") => Set(call, request.SetHeader(String(call, 1), String(call, 2))),
            (RDWebHttpRequest request, "SETTEXT") => Set(call, request.SetText(String(call, 1), String(call, 2) is { Length: > 0 } type
                ? type
                : RDWebHttpRequest.DefaultContentType)),
            (RDWebHttpRequest request, "ADDFORMFIELD") => Set(call, request.AddFormField(String(call, 1), String(call, 2))),

            (RDWebHttpResponse response, "STATUSCODE") => Success(new VBLongValue(response.StatusCode)),
            (RDWebHttpResponse response, "REASONPHRASE") => Success(new VBStringValue(response.ReasonPhrase)),
            (RDWebHttpResponse response, "ISSUCCESSSTATUSCODE") => Success(response.IsSuccessStatusCode ? VBBooleanValue.True : VBBooleanValue.False),
            (RDWebHttpResponse response, "HEADER") => Success(new VBStringValue(response.Header(String(call, 1)))),
            (RDWebHttpResponse response, "ALLHEADERS") => Success(new VBStringValue(response.AllHeaders)),
            (RDWebHttpResponse response, "CONTENTTYPE") => Success(new VBStringValue(response.ContentType)),
            (RDWebHttpResponse response, "TEXT") => Success(new VBStringValue(response.Text)),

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
            // one function: a second one would leave one of the two never asked.
            (RDWebApplicationBuilder builder, "USEEXCEPTIONHANDLER") => builder.ExceptionHandler.Length > 0
                ? Refused(call, RDWebCallResources.Handler_Named, call.Request.Member.Name)
                : Recorded(call, String(call, 1), name => builder.ExceptionHandler = name),

            (RDWebServiceCollection services, "ADDTRANSIENT") => Registered(call, services, "Transient"),
            (RDWebServiceCollection services, "ADDSCOPED") => Registered(call, services, "Scoped"),
            (RDWebServiceCollection services, "ADDSINGLETON") => Registered(call, services, Singleton),

            (RDWebAuthenticationBuilder authentication, "OPENIDCONNECT")
                => Recorded(call, String(call, 1), name => authentication.Schemes.Add(("OpenIdConnect", name))),
            (RDWebAuthenticationBuilder authentication, "JWTBEARER")
                => Recorded(call, String(call, 1), name => authentication.Schemes.Add(("JwtBearer", name))),

            (RDWebAuthorizationBuilder authorization, "ADDPOLICY") => Policy(call, authorization),

            _ => call.NotSupported(),
        };
    }

    // a service is a name, the text of the type a parameter declares, and a factory, the text of a class or a Module.Function, or an object: both are
    // required. A scoped or transient service takes a class's default instance, which stands for its class. A singleton takes any object, which is the
    // service: the host refuses one whose class can hold state. A class that is made is the program's, so an object of one of a project it references
    // keeps its project's name (Shop.Prices), which no class of the program has.
    private RuntimeSemanticsEvaluationResult Registered(ExtensionCall call, RDWebServiceCollection services, string lifetime)
    {
        if (TextOrClass(call, 1, out var name, out var type) is { } noName)
        {
            return noName;
        }

        if (type is not null)
        {
            return Refused(call, RDWebCallResources.Service_NotText, type.Name);
        }

        if (TextOrClass(call, 2, out var factory, out var made) is { } noFactory)
        {
            return noFactory;
        }

        if (name.Length == 0)
        {
            return Refused(call, RDWebCallResources.Name_Empty, call.Request.Member.Name);
        }

        var isSingleton = lifetime == Singleton;
        if (made is not null)
        {
            if (made.GetProperty(SymbolProperties.Library) is { Length: > 0 } project)
            {
                factory = $"{project}.{made.Name}";
            }
            else if (isSingleton || IsDefaultInstance(call.Value(2), made))
            {
                factory = made.Name;
            }
            else
            {
                return Refused(call, RDWebCallResources.Service_ObjectFactory, call.Request.Member.Name, name, made.Name);
            }
        }

        if (factory.Length == 0)
        {
            return Refused(call, RDWebCallResources.Service_NoFactory, call.Request.Member.Name, name);
        }

        services.Registrations.Add((name, lifetime, factory, made is null ? "factory" : isSingleton ? "instance" : "class"));
        return Success(VBVoidValue.Void);
    }

    // whether an object is the default instance of its class, a class of the program: the one the class's name holds. Any other one was made for its state,
    // which is lost with the machine that runs Program.Run.
    private bool IsDefaultInstance(VBTypedValue? value, VBClassModuleSymbol of)
    {
        var resolver = session.Symbols.Resolver;
        return value is VBObjectValue given && resolver.TryGetAddress(new VBPredeclaredInstanceSymbol(of), out var address)
            && resolver.TryRead(address, out var holder) && holder.Value is VBRuntimeValue<VBRuntimeObjectId> { StoredValue: var held }
            && held.Equals(given.Value);
    }

    // an argument that names a class or is a text: the class of the object it is, whose default member is not read, or the text any other value is
    // let-coerced to. The error the coercion raises, when it raises one.
    private RuntimeSemanticsEvaluationResult? TextOrClass(ExtensionCall call, int position, out string text, out VBClassModuleSymbol? of)
    {
        (text, of) = (string.Empty, null);
        if (call.Value(position) is VBObjectValue held && session.Symbols.TryGetInstance(held.Value, out var instance))
        {
            of = instance.ClassModule;
            return null;
        }

        var coerced = call.Coerce(position, VBStringType.TypeInfo);
        if (coerced is { IsSuccess: true, Result: VBStringValue written })
        {
            text = written.Value;
        }

        return coerced is { IsSuccess: false } ? coerced : null;
    }

    // a policy is met by a role, a claim, or a claim of a value, of a user its scheme signs in: a name, and a role, a claim or a scheme, are required, and
    // a value is a claim's.
    private RuntimeSemanticsEvaluationResult Policy(ExtensionCall call, RDWebAuthorizationBuilder authorization)
    {
        var (name, role, claim, value, scheme) = (String(call, 1), String(call, 2), String(call, 3), String(call, 4), String(call, 5));
        if (name.Length == 0)
        {
            return Refused(call, RDWebCallResources.Name_Empty, call.Request.Member.Name);
        }

        if ((role.Length == 0 && claim.Length == 0 && scheme.Length == 0) || (value.Length != 0 && claim.Length == 0))
        {
            return Refused(call, RDWebCallResources.Policy_Incomplete, name);
        }

        authorization.Policies.Add((name, role, claim, value, scheme));
        return Success(VBVoidValue.Void);
    }

    // a name the call records, which is required.
    private RuntimeSemanticsEvaluationResult Recorded(ExtensionCall call, string name, Action<string> record)
    {
        if (name.Length == 0)
        {
            return Refused(call, RDWebCallResources.Name_Empty, call.Request.Member.Name);
        }

        record(name);
        return Success(VBVoidValue.Void);
    }

    // error 5 of a call Program.Run makes, whose description says what to write: the host's startup error shows it. The text quotes a class of the program
    // or the name a registration is made under, and no other argument, which can be a setting's value.
    private RuntimeSemanticsEvaluationResult Refused(ExtensionCall call, string format, params object[] values)
        => runtime.Error(InvalidProcedureCallOrArgument, string.Format(CultureInfo.CurrentUICulture, format, values), Library, call.Request.CallSite,
            call.Request.Describe());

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
        RDWebHttpRequest => "HttpRequestMessage",
        RDWebHttpResponse => "HttpResponseMessage",
        RDWebDatabase => "Database",
        RDWebRows => "Rows",
        RDWebRow => "Row",
        _ => throw new ArgumentException($"The RDWeb library makes no object of a {handle.GetType().Name}.", nameof(handle)),
    };

    // an argument let-coerced to a String; an empty string for one that is omitted or does not coerce.
    private static string String(ExtensionCall call, int position)
        => call.Coerce(position, VBStringType.TypeInfo) is { IsSuccess: true, Result: VBStringValue text } ? text.Value : string.Empty;

    private static RuntimeSemanticsEvaluationResult Success(VBTypedValue value) => RuntimeSemanticsEvaluationResult.Success(value);
}
