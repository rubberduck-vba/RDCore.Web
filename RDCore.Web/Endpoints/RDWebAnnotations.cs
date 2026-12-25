using Microsoft.AspNetCore.Http;
using RDCore.SDK.Extensibility.Annotations;

namespace RDCore.Web.Endpoints;

/// <summary>
/// The comment annotations of RDCore.Web: the endpoints of an RD-VBA module, with <c>'@Controller</c>, <c>'@KeptMachine</c> and
/// <c>'@ControllerFactory</c> on the module and the HTTP method annotations, <c>'@FromBody</c> and <c>'@NewMachine</c> on its procedures; who may reach
/// them, with <c>'@Authorize</c> and <c>'@AllowAnonymous</c> on the module or a procedure; and the services of a program, with <c>'@Service</c> on a class.
/// </summary>
/// <remarks>
/// They are RD-VBA comment annotations (<strong>RD-VBAL §3.0.1.1</strong>): to MS-VBA they are comments. <c>'@Controller</c>, <c>'@KeptMachine</c>,
/// <c>'@ControllerFactory</c> and <c>'@Service</c> are module annotations, written in the module's declarations section; the others are member annotations,
/// written immediately above the procedure. The HTTP method annotations each take one optional string argument, their route template.
/// </remarks>
public static class RDWebAnnotations
{
    // the annotations the readers look for are this extension's: the catalogue that says what each annotates (RDWebAnnotationDeclarations).
    internal static AnnotationCatalogue Catalogue { get; } = new([new AnnotationSet { Declarations = [.. new RDWebAnnotationDeclarations().Declarations] }]);

    /// <summary>
    /// The module annotation that makes a module a controller: <c>'@Controller("orders")</c>. Its argument is the route that prefixes the routes of the
    /// module's endpoints; without one, the module's name less a <c>Controller</c> suffix is (<see cref="RDWebEndpoint.ConventionalRouteOf"/>).
    /// </summary>
    public const string Controller = "Controller";

    /// <summary>
    /// The member annotation that serves a procedure for the HTTP <c>GET</c> method: <c>'@HttpGet("{id}")</c>.
    /// </summary>
    public const string HttpGet = "HttpGet";

    /// <summary>
    /// The member annotation that serves a procedure for the HTTP <c>POST</c> method: <c>'@HttpPost</c>. The request's JSON body binds to the parameter
    /// <see cref="FromBody"/> names, else to the first parameter of the procedure that its route does not name.
    /// </summary>
    public const string HttpPost = "HttpPost";

    /// <summary>
    /// The member annotation that serves a procedure for the HTTP <c>PUT</c> method: <c>'@HttpPut("{id}")</c>. Its body binds as a <c>POST</c>'s does.
    /// </summary>
    public const string HttpPut = "HttpPut";

    /// <summary>
    /// The member annotation that serves a procedure for the HTTP <c>PATCH</c> method: <c>'@HttpPatch("{id}")</c>. Its body binds as a <c>POST</c>'s
    /// does.
    /// </summary>
    public const string HttpPatch = "HttpPatch";

    /// <summary>
    /// The member annotation that serves a procedure for the HTTP <c>DELETE</c> method: <c>'@HttpDelete("{id}")</c>. Its body binds only to the
    /// parameter <see cref="FromBody"/> names.
    /// </summary>
    public const string HttpDelete = "HttpDelete";

    /// <summary>
    /// The member annotation that serves a procedure for the HTTP <c>HEAD</c> method: <c>'@HttpHead</c>. The response has no body.
    /// </summary>
    public const string HttpHead = "HttpHead";

    /// <summary>
    /// The member annotation that serves a procedure for the HTTP <c>OPTIONS</c> method: <c>'@HttpOptions</c>.
    /// </summary>
    public const string HttpOptions = "HttpOptions";

    /// <summary>
    /// The member annotation that names the parameter the request's JSON body binds to: <c>'@FromBody("order")</c>, written immediately above the
    /// procedure with its HTTP method annotations. It makes the binding explicit; without it, the body of a <c>POST</c>, a <c>PUT</c> or a <c>PATCH</c>
    /// binds to the first parameter the route does not bind, and the body of a <c>DELETE</c> to none. It names a parameter because a parameter list holds
    /// no comment. A <c>GET</c>, a <c>HEAD</c> and an <c>OPTIONS</c> bind no body.
    /// </summary>
    public const string FromBody = "FromBody";

    /// <summary>
    /// The module annotation that keeps a machine for each value of a route parameter of a controller: <c>'@KeptMachine("game")</c>, written in the
    /// declarations section with <c>'@Controller</c>. Its argument names the route parameter whose value is the machine's key. A request to an endpoint of
    /// the controller runs on the machine of its key, which is never reset, instead of a machine of the pool (<see cref="Machines.RDWebKeptMachines"/>).
    /// The route parameter binds to the procedure's parameter of its name, when the procedure has one.
    /// </summary>
    public const string KeptMachine = "KeptMachine";

    /// <summary>
    /// The member annotation that makes the machine of a request's key before the procedure runs on it: <c>'@NewMachine</c>, written immediately above
    /// the procedure with its HTTP method annotations, in a controller that has <see cref="KeptMachine"/>. A request to any other endpoint of the
    /// controller runs on the machine its key already has.
    /// </summary>
    public const string NewMachine = "NewMachine";

    /// <summary>
    /// The module annotation that names the factory of a controller class with a default instance: <c>'@ControllerFactory("Make")</c>. The default
    /// instance runs the factory for each request, and the action runs on the object it returns. Without it, the factory is <c>Create</c>
    /// (<see cref="Services.RDWebServiceReader.DefaultFactory"/>).
    /// </summary>
    public const string ControllerFactory = "ControllerFactory";

    /// <summary>
    /// The module annotation that makes a class a service of the program: <c>'@Service</c>, <c>'@Service("IOrderRepository")</c> or
    /// <c>'@Service("IClock", "Singleton")</c>. Its first argument is the service's name, the type a parameter declares to be given it, and the class's own
    /// name without one; its second is the service's lifetime, <c>Scoped</c> without one (<see cref="Services.RDWebServiceReader"/>).
    /// </summary>
    public const string Service = "Service";

    /// <summary>
    /// The annotation that lets only a signed-in user reach a controller or an action: <c>'@Authorize</c> or <c>'@Authorize("Admins")</c>, written above
    /// the header of the controller's block, in its declarations section with a blank line under it, or immediately above the procedure: right above the
    /// first one, it is that procedure's alone, and written there with <c>'@Controller</c> it is illegal (<c>RDW00009</c>). Its argument names a policy the
    /// user must meet, one that <c>Program.Run</c> adds; without one, any signed-in user does.
    /// </summary>
    public const string Authorize = "Authorize";

    /// <summary>
    /// The annotation that lets any request reach a controller or an action, signed in or not, though the controller has <see cref="Authorize"/>:
    /// <c>'@AllowAnonymous</c>, written above the header of the controller's block, in its declarations section with a blank line under it, or immediately
    /// above the procedure: right above the first one, it is that procedure's alone.
    /// </summary>
    public const string AllowAnonymous = "AllowAnonymous";

    /// <summary>
    /// The HTTP method a member annotation serves its procedure for.
    /// </summary>
    /// <param name="annotationName">The name of the annotation, compared without regard to case, as RD-VBA names are.</param>
    /// <returns>
    /// <c>GET</c> for <see cref="HttpGet"/>, <c>POST</c> for <see cref="HttpPost"/>, <c>PUT</c> for <see cref="HttpPut"/>, <c>PATCH</c> for
    /// <see cref="HttpPatch"/>, <c>DELETE</c> for <see cref="HttpDelete"/>, <c>HEAD</c> for <see cref="HttpHead"/> and <c>OPTIONS</c> for
    /// <see cref="HttpOptions"/>; <see langword="null"/> for any other annotation.
    /// </returns>
    public static string? HttpMethodOf(string annotationName)
        => Methods.TryGetValue(annotationName, out var method) ? method : null;

    /// <summary>
    /// Whether a request of an HTTP method binds its body to the first parameter its route does not bind, when no <see cref="FromBody"/> names one.
    /// </summary>
    /// <param name="httpMethod">The HTTP method of an endpoint, as <see cref="HttpMethodOf"/> gives it.</param>
    /// <returns><see langword="true"/> for <c>POST</c>, <c>PUT</c> and <c>PATCH</c>.</returns>
    public static bool BindsBodyImplicitly(string httpMethod)
        => HttpMethods.IsPost(httpMethod) || HttpMethods.IsPut(httpMethod) || HttpMethods.IsPatch(httpMethod);

    /// <summary>
    /// Whether a request of an HTTP method binds a body at all: to the parameter <see cref="FromBody"/> names, or as <see cref="BindsBodyImplicitly"/> says.
    /// </summary>
    /// <param name="httpMethod">The HTTP method of an endpoint, as <see cref="HttpMethodOf"/> gives it.</param>
    /// <returns><see langword="true"/> for <c>POST</c>, <c>PUT</c>, <c>PATCH</c> and <c>DELETE</c>.</returns>
    public static bool BindsBody(string httpMethod) => BindsBodyImplicitly(httpMethod) || HttpMethods.IsDelete(httpMethod);

    private static readonly Dictionary<string, string> Methods = new(StringComparer.OrdinalIgnoreCase)
    {
        [HttpGet] = HttpMethods.Get,
        [HttpPost] = HttpMethods.Post,
        [HttpPut] = HttpMethods.Put,
        [HttpPatch] = HttpMethods.Patch,
        [HttpDelete] = HttpMethods.Delete,
        [HttpHead] = HttpMethods.Head,
        [HttpOptions] = HttpMethods.Options,
    };
}
