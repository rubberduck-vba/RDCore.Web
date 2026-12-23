using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Platform.Protocol;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using RDCore.Web.Machines;
using System.Security.Cryptography;
using static RDCore.Web.Tests.Host.RDWebAuthenticationTests;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// <c>'@Authorize</c> and <c>'@AllowAnonymous</c> answer as ASP.NET Core's <c>[Authorize]</c> and <c>[AllowAnonymous]</c> do. Each request is sent to
/// RDWeb, and to a stock ASP.NET Core application of its own whose C# controllers, schemes and policies are written out by hand: a <c>401</c>, a
/// <c>403</c>, a <c>404</c> and a <c>405</c> are the same status, headers and body from both. Both applications are in process on a test server.
/// </summary>
[TestClass]
public sealed class RDWebAuthorizeParityTests
{
    public TestContext TestContext { get; set; } = null!;

    // a key of the site's key id that did not sign for it, and one whose id no issuer has.
    private static readonly RsaSecurityKey ForgedKey = new(RSA.Create(2048)) { KeyId = "site" };
    private static readonly RsaSecurityKey UnknownKey = new(RSA.Create(2048)) { KeyId = "nobody" };

    // the request's Authorization header, by what the row says of it: none; a token of the site that is not valid, and how; a token of the site, or of the
    // other issuer, of a user with the role given.
    private static string? CredentialOf(string what) => what switch
    {
        "none" => null,
        "basic" => "Basic QWRhOnNlY3JldA==",
        "expired" => Bearer(Token(Ada(), expired: true)),
        "not yet valid" => Bearer(Token(Ada(), early: true)),
        "another audience" => Bearer(Token(Ada(), audience: "api://other")),
        "another issuer" => Bearer(Token(Ada(), issuer: OtherIssuer)),
        "bad signature" => Bearer(Token(Ada(), key: ForgedKey)),
        "unknown key" => Bearer(Token(Ada(), key: UnknownKey)),
        "unsigned" => Bearer(Token(Ada(), unsigned: true)),
        _ when what.StartsWith("Other ", StringComparison.Ordinal)
            => Bearer(Token(Ada(what["Other ".Length..]), issuer: OtherIssuer, key: OtherKey)),
        _ => Bearer(Token(Ada(what))),
    };

    private static string Bearer(string token) => $"Bearer {token}";

    private static (string Name, string[] Arguments) Authorize(params string[] policy) => (RDWebAnnotations.Authorize, policy);

    private static (string Name, string[] Arguments) Anonymous() => (RDWebAnnotations.AllowAnonymous, []);

    // a standard-module controller: its own annotations, then a GET for each action's route template, with that action's annotations.
    private static ModuleDocument Controller(string module, string route, (string Name, string[] Arguments)[] annotations,
        params (string Template, (string Name, string[] Arguments)[] Annotations)[] actions)
    {
        var document = ModuleDocument.Standard(module).Annotation(RDWebAnnotations.Controller, route);
        foreach (var (name, arguments) in annotations)
        {
            document.Annotation(name, arguments);
        }

        document.Blank();
        for (var index = 0; index < actions.Length; index++)
        {
            document.Member($"Get{index}", MemberKind.Function,
                [.. actions[index].Annotations, (RDWebAnnotations.HttpGet, [actions[index].Template])], new ModuleDocument.Parameter("id", "Long"));
        }

        return document;
    }

    private static ModuleDocument Anon()
        => Controller("Anon", "api/anon", [Anonymous()], ("{id}", [Authorize()]));

    private static readonly (string, string)[] TwoSchemes = [("JwtBearer", "Site"), ("JwtBearer", "Other")];

    private static string[] SchemeArguments(int schemes)
        => schemes == 1 ? Scheme("Site") : [.. Scheme("Site"), .. Scheme("Other", OtherIssuer, claims: "tid")];

    private async Task<RDWebHostApplication> RDWebAsync(ScriptedProgram program, int schemes = 1)
    {
        var host = await HostAsync(program, TestContext.CancellationToken, SchemeArguments(schemes));
        await host.Application.StartAsync(TestContext.CancellationToken);
        return host;
    }

    // the stock application: ASP.NET Core as a C# developer sets it up, with the C# controllers below. None of RDWeb's registration is used.
    private async Task<WebApplication> StockAsync(int schemes = 1, Action<IServiceCollection>? services = null, Action<WebApplication>? map = null)
    {
        var builder = WebApplication.CreateEmptyBuilder(new() { EnvironmentName = "Production" });
        UseTestServerAndKeys(builder);
        builder.Services.AddRouting();
        builder.Services.AddControllers().AddApplicationPart(typeof(RDWebAuthorizeParityTests).Assembly);
        var authentication = schemes == 1 ? builder.Services.AddAuthentication("Site") : builder.Services.AddAuthentication();
        foreach (var (name, authority) in new[] { ("Site", Issuer), ("Other", OtherIssuer) }.Take(schemes))
        {
            authentication.AddJwtBearer(name, options =>
            {
                options.Authority = authority;
                options.MapInboundClaims = false;
                options.TokenValidationParameters.ValidAudiences = [Audience];
                options.TokenValidationParameters.NameClaimType = "name";
                options.TokenValidationParameters.RoleClaimType = "roles";
            });
        }

        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("Admins", policy => policy.RequireAuthenticatedUser().RequireRole("Admin"));
            options.AddPolicy("FromSite", policy => policy.AddAuthenticationSchemes("Site").RequireAuthenticatedUser());
            options.AddPolicy("FromOther", policy => policy.AddAuthenticationSchemes("Other").RequireAuthenticatedUser());
        });
        services?.Invoke(builder.Services);
        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        map?.Invoke(app);
        await app.StartAsync(TestContext.CancellationToken);
        return app;
    }

    // a response as it is compared: its status, every response and content header by name, and its body.
    private async Task<(int Status, string Headers, string Body)> SendAsync(WebApplication application, string method, string path, string? authorization)
    {
        using var message = new HttpRequestMessage(new HttpMethod(method), path);
        if (authorization is not null)
        {
            message.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        using var response = await application.GetTestClient().SendAsync(message, TestContext.CancellationToken);
        var headers = response.Headers.Concat(response.Content.Headers)
            .Select(header => $"{header.Key}: {string.Join(" | ", header.Value)}")
            .Order(StringComparer.OrdinalIgnoreCase);
        return ((int)response.StatusCode, string.Join('\n', headers), await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    // both answer the expected status; anything but a 200, whose body is each program's own, is the same answer from both.
    private static void AssertSameAnswer(int expected, (int Status, string Headers, string Body) aspNet, (int Status, string Headers, string Body) rdweb)
    {
        Assert.AreEqual(expected, aspNet.Status, "ASP.NET Core's own answer");
        Assert.AreEqual(expected, rdweb.Status, "RDWeb's answer");
        if (expected != 200)
        {
            Assert.AreEqual(aspNet, rdweb);
        }

        if (expected == 401)
        {
            Assert.Contains("WWW-Authenticate: Bearer", rdweb.Headers);
        }
    }

    // sends one request, with one token, to both applications, compares the answers, and checks that RDWeb ran the action for a 200 only.
    private async Task<(string Headers, string Body)> AssertParityAsync(ScriptedProgram program, int schemes, string method, string path,
        string credential, int expected)
    {
        await using var rdweb = await RDWebAsync(program, schemes);
        await using var stock = await StockAsync(schemes);
        var authorization = CredentialOf(credential);

        var aspNet = await SendAsync(stock, method, path, authorization);
        var served = await SendAsync(rdweb.Application, method, path, authorization);

        AssertSameAnswer(expected, aspNet, served);
        Assert.HasCount(expected == 200 ? 1 : 0, Requests(program));
        return (served.Headers, aspNet.Body);
    }

    [TestMethod]
    [DataRow("GET", "api/bare/7", "none", 401)]
    [DataRow("GET", "api/bare/7", "basic", 401)]
    [DataRow("GET", "api/bare/7", "expired", 401)]
    [DataRow("GET", "api/bare/7", "not yet valid", 401)]
    [DataRow("GET", "api/bare/7", "another audience", 401)]
    [DataRow("GET", "api/bare/7", "another issuer", 401)]
    [DataRow("GET", "api/bare/7", "bad signature", 401)]
    [DataRow("GET", "api/bare/7", "unknown key", 401)]
    [DataRow("GET", "api/bare/7", "unsigned", 401)]
    [DataRow("GET", "api/bare/7", "Reader", 200)]
    [DataRow("GET", "api/admins/7", "none", 401)]
    [DataRow("GET", "api/admins/7", "Reader", 403)]
    [DataRow("GET", "api/admins/7", "admin", 403)]
    [DataRow("GET", "api/admins/7", "Admin", 200)]
    [DataRow("GET", "api/bare/admins/7", "Reader", 403)]
    [DataRow("GET", "api/bare/admins/7", "Admin", 200)]
    // what comes before authorization: no route, and another method.
    [DataRow("GET", "api/nothing/7", "none", 404)]
    [DataRow("POST", "api/bare/7", "none", 405)]
    [DataRow("HEAD", "api/bare/7", "none", 405)]
    [DataRow("OPTIONS", "api/bare/7", "none", 405)]
    // AllowAnonymous, on the action, and on the controller over an action's '@Authorize; an invalid token there does not get a 401.
    [DataRow("GET", "api/bare/open/7", "none", 200)]
    [DataRow("GET", "api/bare/open/7", "expired", 200)]
    [DataRow("GET", "api/anon/7", "none", 200)]
    [DataRow("GET", "api/anon/7", "bad signature", 200)]
    public async Task ARequestToAnAuthorizedAction_IsAnsweredAsAspNetCoresAuthorizeAnswersIt(string method, string path, string credential, int expected)
    {
        var program = RDWebAuthenticationTests.Program(Recorded([("JwtBearer", "Site")], Policy("Admins", role: "Admin")), EntryPoint(),
            Controller("Bare", "api/bare", [Authorize()], ("{id}", []), ("admins/{id}", [Authorize("Admins")]), ("open/{id}", [Anonymous()])),
            Controller("Administration", "api/admins", [Authorize("Admins")], ("{id}", [])),
            Anon());

        await AssertParityAsync(program, 1, method, path, credential, expected);
    }

    // a policy name of spaces only names no policy, as for [Authorize]: the default policy applies.
    [TestMethod]
    [DataRow("none", 401)]
    [DataRow("Reader", 200)]
    public async Task APolicyNameOfSpaces_IsTheDefaultPolicy_AsForAspNetCore(string credential, int expected)
    {
        var program = RDWebAuthenticationTests.Program(Recorded([("JwtBearer", "Site")]), EntryPoint(),
            Controller("Spaces", "api/spaces", [], ("{id}", [Authorize("  ")])));

        await AssertParityAsync(program, 1, "GET", "api/spaces/7", credential, expected);
    }

    // with two schemes there is no default: a policy that names none, and a bare '@Authorize, add to the scheme another policy of the endpoint names.
    [TestMethod]
    [DataRow("api/other/admins/7", "none", 401)]
    [DataRow("api/other/admins/7", "Other Reader", 403)]
    [DataRow("api/other/admins/7", "Other Admin", 200)]
    [DataRow("api/other/7", "none", 401)]
    [DataRow("api/other/7", "Other Reader", 200)]
    public async Task WithTwoSchemes_APolicyWithNoSchemeAndABareAuthorize_JoinTheNamedOne_AsForAspNetCore(string path, string credential, int expected)
    {
        var program = RDWebAuthenticationTests.Program(Recorded(TwoSchemes, Policy("Admins", role: "Admin"), Policy("FromOther", scheme: "Other")), EntryPoint(),
            Controller("FromOther", "api/other", [Authorize("FromOther")], ("{id}", [Authorize()]), ("admins/{id}", [Authorize("Admins")])));

        await AssertParityAsync(program, 2, "GET", path, credential, expected);
    }

    [TestMethod]
    [DataRow("none", 401)]
    [DataRow("Reader", 200)]
    [DataRow("Other Reader", 200)]
    public async Task WithTwoSchemes_TwoPoliciesOfTwoSchemes_AreAnsweredAsAspNetCoreAnswersThem(string credential, int expected)
    {
        var program = RDWebAuthenticationTests.Program(Recorded(TwoSchemes, Policy("FromSite", scheme: "Site"), Policy("FromOther", scheme: "Other")),
            EntryPoint(),
            Controller("Either", "api/either", [], ("{id}", [Authorize("FromSite"), Authorize("FromOther")])));

        var (headers, _) = await AssertParityAsync(program, 2, "GET", "api/either/7", credential, expected);

        if (expected == 401)
        {
            Assert.Contains("WWW-Authenticate: Bearer | Bearer", headers, "each of the two schemes challenges");
        }
    }

    [TestMethod]
    [DataRow("none")]
    [DataRow("Other Reader")]
    public async Task WithTwoSchemes_ABareAuthorizeUnderAllowAnonymous_IsServed_AsAspNetCoreServesIt(string credential)
    {
        var program = RDWebAuthenticationTests.Program(Recorded(TwoSchemes), EntryPoint(), Anon());

        await AssertParityAsync(program, 2, "GET", "api/anon/7", credential, 200);
    }

    [TestMethod]
    public async Task AnAllowAnonymousAction_UnderAPolicyOfAScheme_KnowsItsUser_AsAspNetCoresDoes()
    {
        var program = RDWebAuthenticationTests.Program(Recorded(TwoSchemes, Policy("FromOther", scheme: "Other")), EntryPoint(),
            Controller("Known", "api/known", [Authorize("FromOther")], ("open/{id}", [Anonymous()])));

        var (_, aspNet) = await AssertParityAsync(program, 2, "GET", "api/known/open/7", "Other Reader", 200);

        Assert.AreEqual("true", aspNet, "the C# action's user is signed in");
        Assert.IsTrue(UserOf(Requests(program).Single())["isAuthenticated"]!.GetValue<bool>(), "and RD-VBA's is");
    }

    // a standard-module controller's endpoints, mapped by MapRDWebEndpoints into an application that is not the RDCore.Web host, and the pool they run on.
    private async Task<(ScriptedMachine Machine, RDWebMachinePool Pool, RDWebEndpoint[] Endpoints)> MappedAsync(params ModuleDocument[] modules)
    {
        var machine = new ScriptedMachine(_ => ProgramInvocationResult.Returned("ok"));
        var program = new ScriptedProgram(() => machine, [.. modules.Select(module => module.Build())]);
        var pool = await RDWebMachinePool.StartAsync(program, new RDWebMachinePoolOptions { MinMachines = 1, MaxMachines = 1 },
            TestContext.CancellationToken);
        return (machine, pool, [.. RDWebEndpointReader.Read(program)]);
    }

    // the application's own "Admins", and its own policy provider, which makes "Role:<role>" when it is asked for it.
    [TestMethod]
    [DataRow("api/mapped/admins/7", "api/admins/7", "none", 401)]
    [DataRow("api/mapped/admins/7", "api/admins/7", "Reader", 403)]
    [DataRow("api/mapped/admins/7", "api/admins/7", "Admin", 200)]
    [DataRow("api/mapped/made/7", "api/made/7", "none", 401)]
    [DataRow("api/mapped/made/7", "api/made/7", "Reader", 403)]
    [DataRow("api/mapped/made/7", "api/made/7", "Admin", 200)]
    [DataRow("api/mapped/open/7", "api/bare/open/7", "none", 200)]
    public async Task MappedIntoAnotherApplication_AuthorizeUsesItsOwnPolicies(string mapped, string csharp, string credential, int expected)
    {
        var (machine, pool, endpoints) = await MappedAsync(Controller("Mapped", "api/mapped", [], ("admins/{id}", [Authorize("Admins")]),
            ("made/{id}", [Authorize("Role:Admin")]), ("open/{id}", [Anonymous()])));
        await using var machines = pool;
        await using var stock = await StockAsync(services: services => services.AddSingleton<IAuthorizationPolicyProvider, RolePolicyProvider>(),
            map: app => app.MapRDWebEndpoints(endpoints, pool));
        var authorization = CredentialOf(credential);

        var aspNet = await SendAsync(stock, "GET", csharp, authorization);
        var served = await SendAsync(stock, "GET", mapped, authorization);

        AssertSameAnswer(expected, aspNet, served);
        Assert.HasCount(expected == 200 ? 1 : 0, machine.Invocations);
    }

    // with no UseAuthorization, ASP.NET Core fails the request of an endpoint that asks for authorization, rather than serve it.
    [TestMethod]
    public async Task MappedIntoAnApplicationWithoutAuthorization_AnAuthorizedEndpointRunsNothing()
    {
        var (machine, pool, endpoints) = await MappedAsync(Controller("Mapped", "api/mapped", [Authorize()], ("{id}", [])));
        await using var machines = pool;
        var builder = WebApplication.CreateEmptyBuilder(new() { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        await using var app = builder.Build();
        app.UseRouting();
        app.MapRDWebEndpoints(endpoints, pool);
        app.MapGet("csharp", [Microsoft.AspNetCore.Authorization.Authorize] () => "ok");
        await app.StartAsync(TestContext.CancellationToken);

        var aspNet = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => app.GetTestClient().GetAsync("csharp", TestContext.CancellationToken));
        var rdweb = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => app.GetTestClient().GetAsync("api/mapped/7", TestContext.CancellationToken));

        Assert.Contains("UseAuthorization", aspNet.Message);
        Assert.Contains("UseAuthorization", rdweb.Message);
        Assert.IsEmpty(machine.Invocations);
    }

    // a policy provider of an application's own: "Role:<role>" is made when it is asked for; any other name is one the application added.
    private sealed class RolePolicyProvider(IOptions<AuthorizationOptions> options) : IAuthorizationPolicyProvider
    {
        private readonly DefaultAuthorizationPolicyProvider _added = new(options);

        public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _added.GetDefaultPolicyAsync();

        public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => _added.GetFallbackPolicyAsync();

        public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
            => policyName.StartsWith("Role:", StringComparison.Ordinal)
                ? Task.FromResult<AuthorizationPolicy?>(new AuthorizationPolicyBuilder().RequireRole(policyName["Role:".Length..]).Build())
                : _added.GetPolicyAsync(policyName);
    }
}

// the C# controllers of the stock application, each the one a C# developer writes for an RD-VBA controller of the tests above.
[Route("api/bare"), Authorize]
public sealed class StockBareController : ControllerBase
{
    [HttpGet("{id}")]
    public string Get(int id) => "ok";

    [HttpGet("admins/{id}"), Authorize("Admins")]
    public string GetAdmins(int id) => "ok";

    [HttpGet("open/{id}"), AllowAnonymous]
    public string GetOpen(int id) => "ok";
}

[Route("api/admins"), Authorize("Admins")]
public sealed class StockAdminsController : ControllerBase
{
    [HttpGet("{id}")]
    public string Get(int id) => "ok";
}

[Route("api/anon"), AllowAnonymous]
public sealed class StockAnonController : ControllerBase
{
    // the analyzer says what the row checks: [AllowAnonymous] on the class wins.
#pragma warning disable ASP0026
    [HttpGet("{id}"), Authorize]
    public string Get(int id) => "ok";
#pragma warning restore ASP0026
}

[Route("api/spaces")]
public sealed class StockSpacesController : ControllerBase
{
    [HttpGet("{id}"), Authorize("  ")]
    public string Get(int id) => "ok";
}

[Route("api/other"), Authorize("FromOther")]
public sealed class StockOtherController : ControllerBase
{
    [HttpGet("{id}"), Authorize]
    public string Get(int id) => "ok";

    [HttpGet("admins/{id}"), Authorize("Admins")]
    public string GetAdmins(int id) => "ok";
}

[Route("api/either")]
public sealed class StockEitherController : ControllerBase
{
    [HttpGet("{id}"), Authorize("FromSite"), Authorize("FromOther")]
    public string Get(int id) => "ok";
}

[Route("api/known"), Authorize("FromOther")]
public sealed class StockKnownController : ControllerBase
{
    [HttpGet("open/{id}"), AllowAnonymous]
    public bool GetOpen(int id) => User.Identity!.IsAuthenticated;
}

[Route("api/made")]
public sealed class StockMadeController : ControllerBase
{
    [HttpGet("{id}"), Authorize("Role:Admin")]
    public string Get(int id) => "ok";
}
