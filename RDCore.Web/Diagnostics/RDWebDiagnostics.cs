using RDCore.SDK.Extensibility.Diagnostics;

namespace RDCore.Web.Diagnostics;

/// <summary>
/// The diagnostics RDCore.Web reports of the endpoints a module declares, under its own prefix (<see cref="Prefix"/>): the RDWeb extension's
/// analyzers report them, and each code has a page under <see cref="HelpBaseUri"/>.
/// </summary>
public static class RDWebDiagnostics
{
    /// <summary>
    /// The prefix of RDCore.Web's diagnostic codes: <c>RDW</c>.
    /// </summary>
    public const string Prefix = "RDW";

    /// <summary>
    /// The address of the pages of RDCore.Web's diagnostics: the page of a code is <c>&lt;HelpBaseUri&gt;/&lt;code&gt;.html</c>, its code in lowercase.
    /// </summary>
    public const string HelpBaseUri = "https://rubberduck-vba.github.io/RDCore.Web/diagnostics";

    /// <summary>
    /// <c>RDW00001</c>: the request body of an action binds to a parameter that no <c>'@FromBody</c> names (<see cref="ImplicitBodyBindingAnalyzer"/>).
    /// </summary>
    public static RDCoreDiagnosticCode ImplicitBodyBinding { get; } = new(Prefix, 1);

    /// <summary>
    /// <c>RDW00002</c>: a parameter of an action that takes a body is bound by neither the route nor the body (<see cref="SeveralBodyParametersAnalyzer"/>).
    /// </summary>
    public static RDCoreDiagnosticCode SeveralBodyParameters { get; } = new(Prefix, 2);

    /// <summary>
    /// <c>RDW00003</c>: a member of the class an action's body or returned value is an object of does not come back as it went out through JSON
    /// (<see cref="MemberNotRoundTrippedAnalyzer"/>).
    /// </summary>
    public static RDCoreDiagnosticCode MemberNotRoundTripped { get; } = new(Prefix, 3);

    /// <summary>
    /// <c>RDW00005</c>: two classes of a program declare one <c>'@Service</c> name. The host refuses the program at startup
    /// (<see cref="Services.RDWebServiceReader.Distinct"/>); no analyzer reports it in the editor.
    /// </summary>
    public static RDCoreDiagnosticCode DuplicateServiceName { get; } = new(Prefix, 5);

    /// <summary>
    /// <c>RDW00006</c>: a parameter of the factory of a controller or a service is not of an object type, and no service can be given it
    /// (<see cref="NonObjectFactoryParameterAnalyzer"/>).
    /// </summary>
    public static RDCoreDiagnosticCode NonObjectFactoryParameter { get; } = new(Prefix, 6);

    /// <summary>
    /// <c>RDW00007</c>: a call of <c>Results.Status</c> gives a code that is not an HTTP status code, from 100 to 599
    /// (<see cref="StatusCodeOutOfRangeAnalyzer"/>).
    /// </summary>
    public static RDCoreDiagnosticCode StatusCodeOutOfRange { get; } = new(Prefix, 7);

    /// <summary>
    /// <c>RDW00008</c>: a <c>'@KeptMachine</c> whose key is left out or is not a name or a string literal, or that text follows with no colon
    /// (<see cref="MalformedKeptMachineKeyAnalyzer"/>).
    /// The host refuses the program at startup.
    /// </summary>
    public static RDCoreDiagnosticCode MalformedKeptMachineKey { get; } = new(Prefix, 8);

    /// <summary>
    /// <c>RDW00009</c>: in a module that serves an endpoint, an <c>'@Authorize</c> with an argument after a policy left out, with a malformed name, that
    /// protects no endpoint, that is written with <c>'@Controller</c> directly above an action, whose controller has <c>'@AllowAnonymous</c>, or that is
    /// named in the text after another annotation (<see cref="IllegalAuthorizeAnalyzer"/>, <see cref="IllegalAuthorizeInFileOfBlocksAnalyzer"/>).
    /// The host refuses the program at startup.
    /// </summary>
    public static RDCoreDiagnosticCode IllegalAuthorize { get; } = new(Prefix, 9);

    /// <summary>
    /// <c>RDW00010</c>: a parameter of an action that <c>'@HttpGet</c> serves is of a type that no address can give a value to: a class, <c>Object</c>, an
    /// array or a user-defined type (<see cref="ClassParameterOfGetAnalyzer"/>).
    /// The host refuses the program at startup.
    /// </summary>
    public static RDCoreDiagnosticCode ClassParameterOfGet { get; } = new(Prefix, 10);

    /// <summary>
    /// <c>RDW00011</c>: a call of <c>AddScoped</c>, <c>AddTransient</c> or <c>AddSingleton</c> names a class or a function that the program does not have or
    /// that does not give the service, or a class whose <c>Create</c> has no default instance to run on, does not name the service with text, or gives
    /// <c>AddSingleton</c> an object of a class with variables of its own (<see cref="ServiceRegistrationAnalyzer"/>).
    /// </summary>
    public static RDCoreDiagnosticCode UnmakeableServiceRegistration { get; } = new(Prefix, 11);
}
