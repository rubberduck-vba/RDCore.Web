using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Machines;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RDCore.Web.Hosting;

// one request to an endpoint: its arguments bound, the procedure run on a machine of the pool or on the kept machine of its key, and its result written as
// the response.
internal static class RDWebRequests
{
    // how many seconds a refused request is asked to wait before it tries again: a refusal is the pool being busy, which a moment can change.
    private const string RetryAfterSeconds = "1";

    // a key given twice in one object is refused: a JsonObject cannot hold it.
    private static readonly JsonDocumentOptions UniqueKeys = new() { AllowDuplicateProperties = false };

    // dispatch is the endpoint's run with RDWeb's dispatch (RDWebDispatchPlanner); null for a program served as each endpoint's procedure alone.
    // outside Development, an exception of the run or of the writing of its response is a plain 500 of RDWeb's own, logged with its types and stack.
    public static async Task ServeAsync(HttpContext context, RDWebEndpoint endpoint, RDWebMachinePool pool, RDWebKeptMachines? keptMachines,
        RDWebDispatch? dispatch = null)
    {
        try
        {
            await RunAsync(context, endpoint, pool, keptMachines, dispatch);
        }
        catch (Exception exception) when (IsRDWebs(context, exception))
        {
            // the exception itself is not given to the logger, whose formatters write its message, which can hold data.
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory).LogError(
                "{Module}.{Procedure} answered 500: {Exception}.\n{Stack}",
                endpoint.ModuleName, endpoint.ProcedureName, exception.GetType().FullName, StackOf(exception));

            // what the answer had set goes, as it does in the server's own 500. A response that has started cannot be cleared: this throws ASP.NET Core's
            // own exception, and the server ends the connection.
            context.Response.Clear();
            await Results.Problem(statusCode: StatusCodes.Status500InternalServerError).ExecuteAsync(context);
        }
    }

    // false for an exception that ASP.NET Core handles: every one in Development, a request it refuses, and what a visitor's leaving causes.
    private static bool IsRDWebs(HttpContext context, Exception exception)
        => !context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment()
            && exception is not BadHttpRequestException
            && !(context.RequestAborted.IsCancellationRequested && exception is OperationCanceledException or IOException);

    // the exception's stack, then each exception inside it, with its type and stack. No message.
    private static string StackOf(Exception exception)
    {
        IReadOnlyList<Exception> inside = exception switch
        {
            AggregateException aggregate => (IReadOnlyList<Exception>)aggregate.InnerExceptions,
            { InnerException: { } inner } => [inner],
            _ => [],
        };
        return string.Join('\n', inside.Select(each => $"---> {each.GetType().FullName}\n{StackOf(each)}").Prepend(exception.StackTrace ?? string.Empty));
    }

    private static async Task RunAsync(HttpContext context, RDWebEndpoint endpoint, RDWebMachinePool pool, RDWebKeptMachines? keptMachines,
        RDWebDispatch? dispatch)
    {
        var request = context.Request;
        var arguments = ImmutableDictionary.CreateBuilder<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        List<string>? givenSeveral = null;
        foreach (var parameter in endpoint.Parameters.Except(endpoint.ContextParameters, StringComparer.OrdinalIgnoreCase))
        {
            if (endpoint.RouteParameters.Contains(parameter))
            {
                if (request.RouteValues.TryGetValue(parameter, out var value) && value is not null)
                {
                    arguments[parameter] = JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture));
                }
            }
            else if (request.Query.TryGetValue(parameter, out var values) && values.Count > 0)
            {
                arguments[parameter] = JsonValue.Create(values.ToString());
                if (values.Count > 1 && endpoint.SingleValueParameters.Contains(parameter))
                {
                    (givenSeveral ??= []).Add(parameter);
                }
            }
        }

        if (endpoint.BodyParameter is { } body && context.Features.Get<IHttpRequestBodyDetectionFeature>() is { CanHaveBody: true })
        {
            if (!request.HasJsonContentType())
            {
                await Results.Problem(RDWebResources.Request_BodyMustBeJson, statusCode: StatusCodes.Status415UnsupportedMediaType).ExecuteAsync(context);
                return;
            }

            var (isRead, json) = await ReadBodyAsync(request.Body, context.RequestAborted);
            if (!isRead)
            {
                await Results.Problem(RDWebResources.Request_BodyIsNotJson, statusCode: StatusCodes.Status400BadRequest).ExecuteAsync(context);
                return;
            }

            arguments[body] = json;
            givenSeveral?.Remove(body);
        }

        // several values joined by commas can convert to one that nobody sent: "1,2" is 12 to a Long. They are counted here, where they are still apart.
        if (givenSeveral is [var refused, ..])
        {
            await ValueNotValid(refused).ExecuteAsync(context);
            return;
        }

        // kept for the exception handler's run, which is given the same request.
        var described = dispatch is null ? null : RequestOf(context, dispatch.Claims);
        var invocation = described is null
            ? new ProgramInvocation(endpoint.ModuleName, endpoint.ProcedureName, arguments.ToImmutable())
            : dispatch!.InvocationOf(described, arguments.ToImmutable());
        ProgramInvocationResult result;
        if (endpoint.KeptMachineKey is { } keyName)
        {
            // the route matched, so it has the key: the endpoint's route has the parameter.
            var key = Convert.ToString(request.RouteValues[keyName], CultureInfo.InvariantCulture) ?? string.Empty;
            var answer = await keptMachines!.InvokeAsync(key, invocation, endpoint.MakesMachine, context.RequestAborted);
            if (answer.Status is not RDWebKeptMachineStatus.Served)
            {
                if (answer.Status is RDWebKeptMachineStatus.Full)
                {
                    context.Response.Headers.RetryAfter = RetryAfterSeconds;
                }

                await ResponseOf(answer.Status, key).ExecuteAsync(context);
                return;
            }

            result = answer.Result!;
        }
        else
        {
            result = await pool.InvokeAsync(invocation, context.RequestAborted);
        }

        if (result.Outcome is ExecutionOutcome.Refused)
        {
            context.Response.Headers.RetryAfter = RetryAfterSeconds;
        }

        // a visitor who left is owed no answer, so the handler is not run for one. A refused argument is the visitor's mistake, which it is not asked about.
        if (result is { Outcome: ExecutionOutcome.RuntimeError, RefusedArgument: null } && dispatch?.ExceptionHandler is { } handler
            && !context.RequestAborted.IsCancellationRequested)
        {
            var handled = await AnswerOfHandlerAsync(context, endpoint, pool, dispatch, handler, described!, result);
            await handled.ExecuteAsync(context);
            return;
        }

        await (dispatch is not null && result is { Outcome: ExecutionOutcome.Completed, HasValue: true }
            ? AnswerOf(context, endpoint, result)
            : ResponseOf(context, endpoint, result)).ExecuteAsync(context);
    }

    // the exception handler's run for a run-time error no controller answered, on a machine of the pool, asked once: the result it returns, or else the
    // error's own 500. It writes the error's one log line, which has no text of either run: a description can hold the program's data. A visitor who leaves
    // while the function runs is not the function's failure: the line is then the one written when no function is named.
    private static async Task<IResult> AnswerOfHandlerAsync(HttpContext context, RDWebEndpoint endpoint, RDWebMachinePool pool, RDWebDispatch dispatch,
        RDWebExceptionHandler handler, JsonObject request, ProgramInvocationResult error)
    {
        var log = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory);
        var named = $"{handler.Module}.{handler.Function}";
        try
        {
            var handled = await pool.InvokeAsync(dispatch.InvocationOf(handler, request, error), context.RequestAborted);
            if (handled.Outcome is ExecutionOutcome.Interrupted && context.RequestAborted.IsCancellationRequested)
            {
                return Failure(context, endpoint, error, RunTimeErrorProblem(error));
            }

            var answered = handled is { Outcome: ExecutionOutcome.Completed, HasValue: true } ? handled.Value as JsonObject : null;
            switch (answered?["IsResult"]?.GetValueKind())
            {
                case JsonValueKind.True:
                    var answer = AnswerOf(context, endpoint, handled);
                    log.LogWarning("{Module}.{Procedure}: run-time error {Number} ({Code}), answered {Status} by {Handler}.",
                        endpoint.ModuleName, endpoint.ProcedureName, error.ErrorNumber, error.ErrorCode, StatusOf(answered!), named);
                    return answer;
                case JsonValueKind.False:
                    log.LogError("{Module}.{Procedure}: run-time error {Number} ({Code}), not answered by {Handler}.",
                        endpoint.ModuleName, endpoint.ProcedureName, error.ErrorNumber, error.ErrorCode, named);
                    break;
                default:
                    log.LogError("{Module}.{Procedure}: run-time error {Number} ({Code}); {Handler} did not complete: {Outcome}, error {HandlerNumber}.",
                        endpoint.ModuleName, endpoint.ProcedureName, error.ErrorNumber, error.ErrorCode, named, handled.Outcome, handled.ErrorNumber);
                    break;
            }
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return Failure(context, endpoint, error, RunTimeErrorProblem(error));
        }
        catch (Exception exception)
        {
            log.LogError("{Module}.{Procedure}: run-time error {Number} ({Code}); {Handler} did not complete: {Exception}.",
                endpoint.ModuleName, endpoint.ProcedureName, error.ErrorNumber, error.ErrorCode, named, exception.GetType().FullName);
        }

        return InDevelopmentOnly(context, RunTimeErrorProblem(error));
    }

    // the JSON the body holds, read whole: every key and string of it is decoded here, before the program runs. IsRead is false for a body that cannot be
    // read, whatever the parser throws for it. The bytes are received before the try, so the catch covers only their parsing and decoding, and a request
    // that is cancelled, too long or cut short ends as ASP.NET Core ends it.
    private static async Task<(bool IsRead, JsonNode? Json)> ReadBodyAsync(Stream body, CancellationToken cancellationToken)
    {
        using var received = new MemoryStream();
        await body.CopyToAsync(received, cancellationToken);
        received.Position = 0;
        try
        {
            var json = JsonNode.Parse(received, documentOptions: UniqueKeys);
            Decode(json);
            return (true, json);
        }
        catch (Exception)
        {
            return (false, null);
        }
    }

    // the parser checks the form of the text, and decodes a key or a string only when it is asked for: enumerating an object decodes its keys. A number
    // needs no decoding, as its digits are its value. The parser's own limit on depth (64) bounds the recursion.
    private static void Decode(JsonNode? json)
    {
        switch (json)
        {
            case JsonObject members:
                foreach (var (_, value) in members)
                {
                    Decode(value);
                }

                break;
            case JsonArray elements:
                foreach (var element in elements)
                {
                    Decode(element);
                }

                break;
            case JsonValue value when value.GetValueKind() is JsonValueKind.String:
                _ = value.GetValue<string>();
                break;
        }
    }

    // the request as RDWeb.Requests.ContextOf reads it: its method, its path, its headers by name (several values joined by a comma), and its user, signed
    // in or not, with its roles and the claims RD-VBA reads: each of an identity a scheme signed in whose claims names its type. It is made of this request
    // alone, on a kept machine too.
    internal static JsonObject RequestOf(HttpContext context, IReadOnlyDictionary<string, FrozenSet<string>> claimsRead)
    {
        var headers = new JsonObject();
        foreach (var (name, values) in context.Request.Headers)
        {
            headers[name] = values.ToString();
        }

        var user = context.User;
        var claims = new JsonArray();
        foreach (var claim in user.Identities.SelectMany(identity => identity.AuthenticationType is { } scheme && claimsRead.TryGetValue(scheme, out var read)
            ? identity.Claims.Where(each => read.Contains(each.Type)) : []))
        {
            claims.Add(new JsonObject { ["type"] = claim.Type, ["value"] = claim.Value });
        }

        // a role is what ClaimsPrincipal.IsInRole finds, which a policy's role reads: a claim of an identity's own RoleClaimType.
        var roles = user.Identities.SelectMany(identity => identity.FindAll(identity.RoleClaimType)).Select(claim => claim.Value)
            .Distinct(StringComparer.Ordinal);

        return new JsonObject
        {
            ["method"] = context.Request.Method,
            ["path"] = context.Request.Path.Value ?? "/",
            ["headers"] = headers,
            ["user"] = new JsonObject
            {
                ["isAuthenticated"] = user.Identity?.IsAuthenticated ?? false,
                ["name"] = user.Identity?.Name,
                ["claims"] = claims,
                ["roles"] = new JsonArray([.. roles.Select(role => (JsonNode)JsonValue.Create(role))]),
            },
        };
    }

    // what RDWeb.Requests.ResponseOf made of the run's value, an RDWeb.Response, as JSON by its members: an RDWeb.Result's status, location, detail and
    // body, or, for any other value, that value as the body of a Function's 200, and a Sub's 204.
    internal static IResult AnswerOf(HttpContext context, RDWebEndpoint endpoint, ProgramInvocationResult result)
    {
        if (result.Value is not JsonObject answered || answered["IsResult"]?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
        {
            return Failure(context, endpoint, result, Results.Problem(statusCode: StatusCodes.Status500InternalServerError,
                title: string.Format(CultureInfo.CurrentUICulture, RDWebResources.Problem_ResponseUnreadable, endpoint.ModuleName, endpoint.ProcedureName)));
        }

        var body = answered["Body"];
        if (!answered["IsResult"]!.GetValue<bool>())
        {
            return endpoint.ReturnsValue ? Results.Text(body?.ToJsonString() ?? "null", JsonContentType) : Results.NoContent();
        }

        var status = StatusOf(answered);
        var location = answered["Location"]?.GetValue<string>() is { Length: > 0 } written ? written : null;
        var detail = answered["Detail"]?.GetValue<string>() is { Length: > 0 } said ? said : null;
        return status >= StatusCodes.Status400BadRequest && body is null
            ? Results.Problem(detail: detail, statusCode: status)
            : new Answered(status, location, body);
    }

    // a result's status.
    private static int StatusOf(JsonObject answered) => answered["StatusCode"]?.Deserialize<int>() ?? StatusCodes.Status200OK;

    private const string JsonContentType = "application/json; charset=utf-8";

    // what a Location holds that is not ASCII, in runs, so that a surrogate pair is encoded together. A control character is not one of them: it reaches the
    // server as written.
    private static readonly Regex NotAscii = new(@"[^\x00-\x7F\p{Cc}]+");

    // a result's status, with its Location header when it has one, and its body's JSON when it has one.
    private sealed class Answered(int status, string? location, JsonNode? body) : IResult
    {
        public async Task ExecuteAsync(HttpContext context)
        {
            context.Response.StatusCode = status;
            if (location is not null)
            {
                // a Location is ASCII (RFC 9110, 10.2.2): other characters are their UTF-8 bytes, percent-encoded (RFC 3987, 3.1).
                context.Response.Headers.Location = NotAscii.Replace(location, run => Uri.EscapeDataString(run.Value));
            }

            if (body is not null)
            {
                context.Response.ContentType = JsonContentType;
                await context.Response.WriteAsync(body.ToJsonString(), context.RequestAborted);
            }
        }
    }

    // the category of the log of the requests RDWeb answers with a 500 of its own.
    private const string LogCategory = "RDCore.Web.Requests";

    // a 500 of RDWeb's own, not one the program chose: it is logged, and only Development is answered with what happened. An error's description can hold
    // the program's data: it is in no log line, and in no response outside Development.
    private static IResult Failure(HttpContext context, RDWebEndpoint endpoint, ProgramInvocationResult result, IResult inDevelopment)
    {
        // a visitor who left interrupted the run, which is not an error of the site.
        if (result.Outcome is not ExecutionOutcome.Interrupted || !context.RequestAborted.IsCancellationRequested)
        {
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory).LogError(
                "{Module}.{Procedure} answered 500: {Outcome}, error {Number}.",
                endpoint.ModuleName, endpoint.ProcedureName, result.Outcome, result.ErrorNumber);
        }

        return InDevelopmentOnly(context, inDevelopment);
    }

    // what a 500 of RDWeb's own says: what happened, in Development only.
    private static IResult InDevelopmentOnly(HttpContext context, IResult inDevelopment)
        => context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment()
            ? inDevelopment
            : Results.Problem(statusCode: StatusCodes.Status500InternalServerError);

    private static IResult RunTimeErrorProblem(ProgramInvocationResult result) => Results.Problem(
        detail: result.ErrorMessage,
        statusCode: StatusCodes.Status500InternalServerError,
        title: string.Format(CultureInfo.CurrentUICulture, RDWebResources.Problem_RuntimeError, result.ErrorNumber),
        extensions: new Dictionary<string, object?> { ["errorNumber"] = result.ErrorNumber, ["errorCode"] = result.ErrorCode });

    // an argument of the request that its parameter does not take is the visitor's mistake: the answer names the parameter as the program declares it, and
    // has neither the value nor the run-time error.
    private static IResult ValueNotValid(string parameter) => Results.Problem(
        detail: string.Format(CultureInfo.CurrentUICulture, RDWebResources.Request_ValueNotValid, parameter),
        statusCode: StatusCodes.Status400BadRequest);

    private static IResult ResponseOf(HttpContext context, RDWebEndpoint endpoint, ProgramInvocationResult result) => result switch
    {
        { Outcome: ExecutionOutcome.Completed, HasValue: true } => Results.Text(result.Value?.ToJsonString() ?? "null", JsonContentType),
        { Outcome: ExecutionOutcome.Completed } => Results.NoContent(),
        { Outcome: ExecutionOutcome.RuntimeError, RefusedArgument: { } parameter } => ValueNotValid(parameter),
        { Outcome: ExecutionOutcome.RuntimeError } => Failure(context, endpoint, result, RunTimeErrorProblem(result)),
        { Outcome: ExecutionOutcome.Refused } => Results.Problem(
            detail: result.ErrorMessage,
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: RDWebResources.Problem_Refused),
        // an End statement ends a kept machine, which is what the request asked for.
        { Outcome: ExecutionOutcome.Halted } when endpoint.KeptMachineKey is not null => Results.NoContent(),
        { Outcome: ExecutionOutcome.NotFound } => Failure(context, endpoint, result, Results.Problem(
            detail: result.ErrorMessage,
            statusCode: StatusCodes.Status500InternalServerError,
            title: string.Format(CultureInfo.CurrentUICulture, RDWebResources.Problem_NotFound, endpoint.ModuleName, endpoint.ProcedureName))),
        _ => Failure(context, endpoint, result, Results.Problem(
            detail: result.ErrorMessage,
            statusCode: StatusCodes.Status500InternalServerError,
            title: string.Format(
                CultureInfo.CurrentUICulture, RDWebResources.Problem_DidNotComplete, endpoint.ModuleName, endpoint.ProcedureName, result.Outcome))),
    };

    // a request that reached no kept machine.
    private static IResult ResponseOf(RDWebKeptMachineStatus status, string key) => status switch
    {
        RDWebKeptMachineStatus.NoMachine => Results.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: string.Format(CultureInfo.CurrentUICulture, RDWebResources.Problem_NoMachine, key)),
        RDWebKeptMachineStatus.AlreadyMade => Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: string.Format(CultureInfo.CurrentUICulture, RDWebResources.Problem_MachineAlreadyMade, key)),
        _ => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: RDWebResources.Problem_MachinesFull),
    };
}
