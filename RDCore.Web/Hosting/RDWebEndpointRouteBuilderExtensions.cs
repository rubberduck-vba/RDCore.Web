using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using RDCore.Web.Endpoints;
using RDCore.Web.Machines;
using System.Globalization;

namespace RDCore.Web.Hosting;

/// <summary>
/// Maps the endpoints of an RD-VBA application into ASP.NET Core routing.
/// </summary>
public static class RDWebEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps each endpoint to its route and HTTP method, served by the procedure that declares it.
    /// </summary>
    /// <param name="routes">The application's routes.</param>
    /// <param name="endpoints">The endpoints the application's controller modules declare.</param>
    /// <param name="pool">The machines that run the procedures.</param>
    /// <returns>A builder of the conventions of every endpoint mapped, such as an authorization policy.</returns>
    /// <remarks>
    /// <para>
    /// <c>'@Authorize</c> is mapped as <see cref="AuthorizeAttribute"/> with the policy it names, and <c>'@AllowAnonymous</c> as
    /// <see cref="AllowAnonymousAttribute"/>. The application's own authorization reads them.
    /// </para>
    /// <list type="bullet">
    /// <item>A route parameter binds to the procedure's parameter of that name, as a string; a query string value binds to a parameter the route does not
    /// bind, by its name. The request's JSON body binds to <see cref="RDWebEndpoint.BodyParameter"/>.</item>
    /// <item>A value the procedure returns is the response's JSON body (<c>200</c>); a procedure that returns none answers <c>204</c>.</item>
    /// <item>A run-time error the procedure does not handle answers <c>500</c> with a problem details body (RFC 9457). A request the pool refuses, because no
    /// machine was idle in time or the machine refused it, answers <c>503</c> with a <c>Retry-After</c> of one second; any other outcome answers
    /// <c>500</c>.</item>
    /// <item>In the Development environment, the body of a <c>500</c> says what happened: for a run-time error, its description, its <c>errorNumber</c> and
    /// its diagnostic code, <c>errorCode</c>. In any other environment, it has only the <c>type</c>, <c>title</c> and <c>status</c> ASP.NET Core gives a
    /// <c>500</c>. Each such answer is logged as an error in the category <c>RDCore.Web.Requests</c>, with the
    /// outcome, the error's number, the endpoint's module and the procedure, and without the error's description;
    /// a run that a visitor who left interrupted is not logged.</item>
    /// <item>Outside the Development environment, an exception thrown while a request is run or answered is such a plain <c>500</c> too, logged with the
    /// endpoint's module and procedure, the types of the exception and of each one inside it, and their stacks, without any message. The application's own
    /// exception handler does not see it. A <see cref="BadHttpRequestException"/>, and what a visitor's leaving causes, stay ASP.NET Core's.</item>
    /// <item>A value of the request that its parameter does not take, or none for a parameter that is not <c>Optional</c>, answers <c>400</c>: the answer
    /// names the parameter, and the procedure does not run.</item>
    /// <item>A body that is not valid JSON answers <c>400</c>, and one that is not of the JSON media type answers <c>415</c>, before the procedure
    /// runs.</item>
    /// </list>
    /// </remarks>
    /// <exception cref="ArgumentException">An endpoint keeps a machine for each key (<see cref="RDWebEndpoint.KeptMachineKey"/>).</exception>
    public static IEndpointConventionBuilder MapRDWebEndpoints(this IEndpointRouteBuilder routes, IEnumerable<RDWebEndpoint> endpoints,
        RDWebMachinePool pool)
        => routes.MapRDWebEndpoints(endpoints, pool, keptMachines: null);

    /// <summary>
    /// Maps each endpoint to its route and HTTP method, served by the procedure that declares it: on a machine of the pool, or on the kept machine of its
    /// key for an endpoint of a controller that has <c>'@KeptMachine</c>.
    /// </summary>
    /// <param name="routes">The application's routes.</param>
    /// <param name="endpoints">The endpoints the application's controller modules declare.</param>
    /// <param name="pool">The machines that run the procedures of the endpoints that keep none.</param>
    /// <param name="keptMachines">
    /// The machines kept for the keys of the endpoints that keep them; <see langword="null"/> when no endpoint does.
    /// </param>
    /// <returns>A builder of the conventions of every endpoint mapped, such as an authorization policy.</returns>
    /// <remarks>
    /// <c>'@Authorize</c> and <c>'@AllowAnonymous</c> are mapped as <see cref="AuthorizeAttribute"/> and <see cref="AllowAnonymousAttribute"/>.
    /// A request to an endpoint that keeps machines is answered as a request to the pool is, and also:
    /// <list type="bullet">
    /// <item><c>404</c> with a problem details body when its key has no machine, and the endpoint does not make one;</item>
    /// <item><c>409</c> when the endpoint makes a machine (<c>'@NewMachine</c>), and its key has one already;</item>
    /// <item><c>503</c> with a <c>Retry-After</c> of one second when it would make one more machine than
    /// <see cref="RDWebKeptMachinesOptions.MaxMachines"/>;</item>
    /// <item><c>204</c> when the procedure ends its machine with an <c>End</c> statement.</item>
    /// </list>
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// An endpoint keeps a machine for each key (<see cref="RDWebEndpoint.KeptMachineKey"/>), and <paramref name="keptMachines"/> is
    /// <see langword="null"/>.
    /// </exception>
    public static IEndpointConventionBuilder MapRDWebEndpoints(this IEndpointRouteBuilder routes, IEnumerable<RDWebEndpoint> endpoints,
        RDWebMachinePool pool, RDWebKeptMachines? keptMachines)
        => routes.MapRDWebEndpoints(endpoints, pool, keptMachines, dispatches: null);

    // the endpoints, each served with the run RDWeb's dispatch planned for it when the program is served with it (RDWebDispatchPlanner.Applies): the
    // host plans them all before it starts the pool.
    internal static IEndpointConventionBuilder MapRDWebEndpoints(this IEndpointRouteBuilder routes, IEnumerable<RDWebEndpoint> endpoints,
        RDWebMachinePool pool, RDWebKeptMachines? keptMachines, IReadOnlyDictionary<RDWebEndpoint, RDWebDispatch>? dispatches)
    {
        var all = endpoints.ToArray();
        if (keptMachines is null && all.FirstOrDefault(endpoint => endpoint.KeptMachineKey is not null) is { } kept)
        {
            throw new ArgumentException(string.Format(CultureInfo.CurrentUICulture, RDWebResources.Hosting_NoKeptMachines, kept.HttpMethod, kept.Route,
                kept.ModuleName, kept.ProcedureName), nameof(keptMachines));
        }

        var group = routes.MapGroup(string.Empty);
        foreach (var endpoint in all)
        {
            var dispatch = dispatches?[endpoint];
            var mapped = group
                .MapMethods(endpoint.Route, [endpoint.HttpMethod], context => RDWebRequests.ServeAsync(context, endpoint, pool, keptMachines, dispatch))
                .WithDisplayName($"{endpoint.HttpMethod} {endpoint.Route} ({endpoint.ModuleName}.{endpoint.ProcedureName})");

            // '@Authorize is [Authorize] and '@AllowAnonymous is [AllowAnonymous]: ASP.NET Core's authorization reads them, and answers.
            foreach (var policy in endpoint.AuthorizePolicies)
            {
                mapped.WithMetadata(new AuthorizeAttribute(policy));
            }

            if (endpoint.AllowsAnonymous)
            {
                mapped.WithMetadata(new AllowAnonymousAttribute());
            }
        }

        return group;
    }
}
