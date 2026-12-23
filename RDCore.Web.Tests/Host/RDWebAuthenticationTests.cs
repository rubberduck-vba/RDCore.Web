using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using RDCore.SDK.Model.AST.Declarations;
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The host's authentication, in process on a test server: the bearer schemes its configuration declares and <c>Program.Run</c> names, the policies of
/// <c>'@Authorize</c>, what RD-VBA reads of the user, the forwarded headers it believes, and each startup error. Tokens are signed by the class's own keys,
/// which the schemes are given in place of their issuer's metadata: nothing is fetched.
/// </summary>
[TestClass]
public sealed class RDWebAuthenticationTests
{
    public TestContext TestContext { get; set; } = null!;

    // internal: RDWebAuthorizeParityTests shares the issuers, their keys, the tokens, the schemes, the program and the host on a test server.
    internal const string Issuer = "https://issuer.test/tenant/v2.0";
    internal const string OtherIssuer = "https://other.test/v2.0";
    internal const string Audience = "api://site";

    private static readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "site" };
    internal static readonly RsaSecurityKey OtherKey = new(RSA.Create(2048)) { KeyId = "other" };

    // a token of the issuer, for the audience, signed by the key (none when unsigned), valid for two hours around now, or that ended an hour ago (expired),
    // or that starts in an hour (early).
    internal static string Token(Dictionary<string, object> claims, string issuer = Issuer, string audience = Audience, RsaSecurityKey? key = null,
        bool expired = false, bool early = false, bool unsigned = false)
    {
        var now = DateTime.UtcNow;
        var expires = expired ? now.AddHours(-1) : early ? now.AddHours(3) : now.AddHours(1);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = expires.AddHours(-2),
            NotBefore = expires.AddHours(-2),
            Expires = expires,
            Claims = claims,
            SigningCredentials = unsigned ? null : new SigningCredentials(key ?? _key, SecurityAlgorithms.RsaSha256),
        });
    }

    internal static Dictionary<string, object> Ada(params string[] roles) => new()
    {
        ["oid"] = "0001",
        ["tid"] = "tenant",
        ["name"] = "Ada",
        ["azp"] = "client",
        ["roles"] = roles,
    };

    // the arguments that declare a bearer scheme: its issuer, the site's audience, and the claims RD-VBA reads.
    internal static string[] Scheme(string name, string authority = Issuer, string claims = "oid,name")
        =>
        [
            $"--RDWeb:Authentication:{name}:Kind", "JwtBearer", $"--RDWeb:Authentication:{name}:Authority", authority,
            $"--RDWeb:Authentication:{name}:Audiences", Audience, $"--RDWeb:Authentication:{name}:Claims", claims,
        ];

    // what Program.Run recorded: the schemes it names, each a kind and a name, and its policies.
    internal static JsonNode Recorded(IEnumerable<(string Kind, string Name)> schemes, params JsonObject[] policies)
        => JsonValue.Create(new JsonObject
        {
            ["services"] = new JsonArray(),
            ["filters"] = new JsonArray(),
            ["authentication"] = new JsonArray([.. schemes.Select(scheme => (JsonNode)new JsonObject { ["scheme"] = scheme.Kind, ["name"] = scheme.Name })]),
            ["policies"] = new JsonArray([.. policies]),
        }.ToJsonString());

    internal static JsonObject Policy(string name, string role = "", string claim = "", string value = "", string scheme = "") => new()
    {
        ["name"] = name, ["requiredRole"] = role, ["requiredClaim"] = claim, ["claimValue"] = value, ["scheme"] = scheme,
    };

    internal static readonly (string, string)[] Site = [("JwtBearer", "Site")];

    internal static ModuleDocument EntryPoint()
        => ModuleDocument.Standard("Program").Sub("Run", new ModuleDocument.Parameter("builder", "WebApplicationBuilder", "RDWeb"));

    // a standard-module controller at api/orders: GET {id} with the module's annotations, and GET open/{id} with its own as well.
    private static ModuleDocument Orders(string[] module, params (string Name, string[] Arguments)[] open)
    {
        var document = ModuleDocument.Standard("Orders").Annotation(RDWebAnnotations.Controller, "api/orders");
        foreach (var annotation in module)
        {
            document.Annotation(annotation.Split(':')[0], [.. annotation.Split(':').Skip(1)]);
        }

        return document.Blank().Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long"))
            .Member("GetOpen", MemberKind.Function, [.. open, (RDWebAnnotations.HttpGet, ["open/{id}"])], new ModuleDocument.Parameter("id", "Long"));
    }

    // a program whose Program.Run records what is given, and whose requests each answer "ok".
    internal static ScriptedProgram Program(JsonNode recorded, params ModuleDocument[] modules)
        => new(() => new ScriptedMachine(invocation => invocation is { Module: RDWebStartup.ProgramModule, Procedure: RDWebStartup.RunProcedure }
            ? ProgramInvocationResult.Returned(recorded)
            : ProgramInvocationResult.Returned(new JsonObject { ["IsResult"] = false, ["Body"] = "ok" })), [.. modules.Select(module => module.Build())]);

    // a test server whose bearer schemes take the class's keys for their issuers' in place of their metadata.
    internal static void UseTestServerAndKeys(WebApplicationBuilder builder)
    {
        builder.WebHost.UseTestServer();
        builder.Services.PostConfigureAll<JwtBearerOptions>(options =>
        {
            var configuration = new OpenIdConnectConfiguration { Issuer = options.Authority };
            configuration.SigningKeys.Add(options.Authority == Issuer ? _key : OtherKey);
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        });
    }

    // the host, on that test server.
    internal static Task<RDWebHostApplication> HostAsync(ScriptedProgram program, CancellationToken cancellationToken, params string[] args)
        => RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", "app.rdcomposition", .. args], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production",
            },
            (_, _, _) => Task.FromResult<IComposedProgram>(program), cancellationToken, hostFiles: new InMemoryFileProvider(),
            configure: UseTestServerAndKeys);

    private Task<RDWebHostApplication> CreateAsync(ScriptedProgram program, params string[] args)
        => HostAsync(program, TestContext.CancellationToken, args);

    private Task<HttpStatusCode> GetAsync(RDWebHostApplication host, string path, string? token = null) => SendAsync(host, HttpMethod.Get, path, token);

    internal static IEnumerable<ProgramInvocation> Requests(ScriptedProgram program)
        => program.Made.SelectMany(machine => machine.Invocations).Where(invocation => invocation.Module != RDWebStartup.ProgramModule);

    // the user RD-VBA was given with the request: the JSON its context is read from.
    internal static JsonObject UserOf(ProgramInvocation request)
        => JsonNode.Parse(((ProgramValueArgument)request.Calls[0].Arguments.Single()).Value!.GetValue<string>())!["user"]!.AsObject();

    private async Task<RDWebHostApplication> StartedAsync(ScriptedProgram program, params string[] args)
    {
        var host = await CreateAsync(program, args);
        await host.Application.StartAsync(TestContext.CancellationToken);
        return host;
    }

    [TestMethod]
    [DataRow("none")]
    [DataRow("another audience")]
    [DataRow("another issuer")]
    [DataRow("another key")]
    [DataRow("expired")]
    [DataRow("not yet valid")]
    [DataRow("unsigned")]
    public async Task AnAuthorizedEndpoint_Answers401_WithoutAValidToken_AndRunsNothing(string token)
    {
        var program = Program(Recorded(Site), EntryPoint(), Orders([RDWebAnnotations.Authorize]));
        await using var host = await StartedAsync(program, Scheme("Site"));

        var status = await GetAsync(host, "api/orders/7", token switch
        {
            "none" => null,
            "another audience" => Token(Ada(), audience: "api://other"),
            "another issuer" => Token(Ada(), issuer: OtherIssuer),
            "another key" => Token(Ada(), key: OtherKey),
            "expired" => Token(Ada(), expired: true),
            "not yet valid" => Token(Ada(), early: true),
            _ => Token(Ada(), unsigned: true),
        });

        Assert.AreEqual(HttpStatusCode.Unauthorized, status);
        Assert.IsEmpty(Requests(program), "nothing ran");
        var served = await GetAsync(host, "api/orders/7", Token(Ada()));
        Assert.AreEqual(HttpStatusCode.OK, served, "the same endpoint serves a valid token");
    }

    [TestMethod]
    public async Task AValidToken_ReachesTheAction_AndRDVBAReadsOnlyTheAllowListedClaims_AndEveryRole()
    {
        var program = Program(Recorded(Site), EntryPoint(), Orders([RDWebAnnotations.Authorize]));
        await using var host = await StartedAsync(program, Scheme("Site", claims: "oid, name"));

        var status = await GetAsync(host, "api/orders/7", Token(Ada("Admin", "Reader")));

        Assert.AreEqual(HttpStatusCode.OK, status);
        var user = UserOf(Requests(program).Single());
        Assert.IsTrue(user["isAuthenticated"]!.GetValue<bool>());
        Assert.AreEqual("Ada", user["name"]!.GetValue<string>());
        CollectionAssert.AreEquivalent(new[] { "oid=0001", "name=Ada" },
            user["claims"]!.AsArray().Select(claim => $"{claim!["type"]}={claim["value"]}").ToArray(), "tid, azp and roles are not in the allow-list");
        CollectionAssert.AreEquivalent(new[] { "Admin", "Reader" }, user["roles"]!.AsArray().Select(role => role!.GetValue<string>()).ToArray());
    }

    [TestMethod]
    [DataRow("Reader", HttpStatusCode.Forbidden)]
    [DataRow("admin", HttpStatusCode.Forbidden)]
    [DataRow("Admin", HttpStatusCode.OK)]
    public async Task APolicysRole_IsTheTokensRoles(string role, HttpStatusCode expected)
    {
        var program = Program(Recorded(Site, Policy("Admins", role: "Admin")), EntryPoint(), Orders([$"{RDWebAnnotations.Authorize}:Admins"]));
        await using var host = await StartedAsync(program, Scheme("Site"));

        var status = await GetAsync(host, "api/orders/7", Token(Ada(role)));

        Assert.AreEqual(expected, status);
        Assert.HasCount(expected is HttpStatusCode.OK ? 1 : 0, Requests(program), "a request that fails its policy runs nothing");
    }

    [TestMethod]
    [DataRow("client", HttpStatusCode.OK)]
    [DataRow("someone else", HttpStatusCode.Forbidden)]
    public async Task APolicysClaim_IsReadFromTheToken_NotFromTheAllowList(string azp, HttpStatusCode expected)
    {
        var program = Program(Recorded(Site, Policy("Issuance", claim: "azp", value: "client")), EntryPoint(),
            Orders([$"{RDWebAnnotations.Authorize}:Issuance"]));
        await using var host = await StartedAsync(program, Scheme("Site", claims: "oid"));
        var claims = Ada();
        claims["azp"] = azp;

        var status = await GetAsync(host, "api/orders/7", Token(claims));

        Assert.AreEqual(expected, status);
    }

    [TestMethod]
    public async Task AllowAnonymous_LiftsTheControllersAuthorize_ForItsActionOnly()
    {
        var program = Program(Recorded(Site), EntryPoint(), Orders([RDWebAnnotations.Authorize], (RDWebAnnotations.AllowAnonymous, [])));
        await using var host = await StartedAsync(program, Scheme("Site"));

        var open = await GetAsync(host, "api/orders/open/7");
        var closed = await GetAsync(host, "api/orders/7");

        Assert.AreEqual(HttpStatusCode.OK, open);
        Assert.AreEqual(HttpStatusCode.Unauthorized, closed);
        Assert.IsFalse(UserOf(Requests(program).Single())["isAuthenticated"]!.GetValue<bool>());
    }

    [TestMethod]
    [DataRow("Reader", HttpStatusCode.Forbidden)]
    [DataRow("Admin", HttpStatusCode.OK)]
    public async Task TheControllersAuthorize_AndTheActionsPolicy_BothApply(string role, HttpStatusCode expected)
    {
        var program = Program(Recorded(Site, Policy("Admins", role: "Admin")), EntryPoint(),
            Orders([RDWebAnnotations.Authorize], (RDWebAnnotations.Authorize, ["Admins"])));
        await using var host = await StartedAsync(program, Scheme("Site"));

        var status = await GetAsync(host, "api/orders/open/7", Token(Ada(role)));

        Assert.AreEqual(expected, status, "the action needs a signed-in user, as its controller says, who is in Admins, as it says itself");
    }

    [TestMethod]
    public async Task APolicysScheme_AuthenticatesItsRequests_ThoughThereIsNoDefaultScheme()
    {
        var program = Program(Recorded([("JwtBearer", "Site"), ("JwtBearer", "Other")], Policy("FromOther", scheme: "Other")), EntryPoint(),
            Orders([$"{RDWebAnnotations.Authorize}:FromOther"]));
        await using var host = await StartedAsync(program, [.. Scheme("Site"), .. Scheme("Other", OtherIssuer, claims: "tid")]);

        var other = await GetAsync(host, "api/orders/7", Token(Ada(), issuer: OtherIssuer, key: OtherKey));
        var site = await GetAsync(host, "api/orders/7", Token(Ada()));

        Assert.AreEqual(HttpStatusCode.OK, other);
        Assert.AreEqual(HttpStatusCode.Unauthorized, site, "the policy's scheme alone authenticates its requests");
        var claims = UserOf(Requests(program).Single())["claims"]!.AsArray();
        Assert.AreEqual("tid", claims.Single()!["type"]!.GetValue<string>(), "the claims are those its own scheme allows");
    }

    // one key's program, three callers: each request is given its own caller's user, on actions that ask for none.
    [TestMethod]
    public async Task AKeptControllersRequest_IsGivenItsOwnCallersUser_AndNoOneElses()
    {
        var games = ModuleDocument.Standard("Games").Annotation(RDWebAnnotations.Controller, "api/games/{game}")
            .Annotation(RDWebAnnotations.KeptMachine, "game").Blank()
            .Member("Start", MemberKind.Function, [(RDWebAnnotations.NewMachine, []), (RDWebAnnotations.HttpPost, ["new"])])
            .Member("State", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["state"])]);
        var program = Program(Recorded(Site), EntryPoint(), games);
        await using var host = await StartedAsync(program, Scheme("Site"));
        var grace = Ada("Reader");
        grace["oid"] = "0002";
        grace["name"] = "Grace";

        Assert.AreEqual(HttpStatusCode.OK, await SendAsync(host, HttpMethod.Post, "api/games/g1/new", Token(Ada("Admin"))));
        Assert.AreEqual(HttpStatusCode.OK, await GetAsync(host, "api/games/g1/state", Token(grace)));
        Assert.AreEqual(HttpStatusCode.OK, await GetAsync(host, "api/games/g1/state"));

        var seen = program.Made.Last().Invocations.Select(invocation =>
        {
            var user = UserOf(invocation);
            var claims = user["claims"]!.AsArray().Select(claim => $"{claim!["type"]}={claim["value"]}").Order(StringComparer.Ordinal);
            var roles = user["roles"]!.AsArray().Select(role => role!.GetValue<string>());
            return $"{user["isAuthenticated"]!.GetValue<bool>()} {user["name"]?.GetValue<string>()} [{string.Join(",", roles)}] {string.Join(",", claims)}";
        }).ToArray();
        CollectionAssert.AreEqual(new[] { "True Ada [Admin] name=Ada,oid=0001", "True Grace [Reader] name=Grace,oid=0002", "False  [] " }, seen);
    }

    // '@Authorize on a kept controller, or on its actions, is asked of every request: the one that makes its key's program and each that reaches it. Knowing
    // a key is not enough.
    [TestMethod]
    [DataRow("controller")]
    [DataRow("actions")]
    public async Task AKeptControllerWithAuthorize_AsksEveryRequestForItsUser_BeforeAProgramIsMadeOrReached(string writtenOn)
    {
        (string, string[])[] onAction = writtenOn == "actions" ? [(RDWebAnnotations.Authorize, ["Admins"])] : [];
        var games = ModuleDocument.Standard("Games").Annotation(RDWebAnnotations.Controller, "api/games/{game}")
            .Annotation(RDWebAnnotations.KeptMachine, "game");
        if (writtenOn == "controller")
        {
            games.Annotation(RDWebAnnotations.Authorize, "Admins");
        }

        games.Blank()
            .Member("Start", MemberKind.Function, [.. onAction, (RDWebAnnotations.NewMachine, []), (RDWebAnnotations.HttpPost, ["new"])])
            .Member("State", MemberKind.Function, [.. onAction, (RDWebAnnotations.HttpGet, ["state"])]);
        var program = Program(Recorded(Site, Policy("Admins", role: "Admin")), EntryPoint(), games);
        await using var host = await StartedAsync(program, Scheme("Site"));
        var madeAtStartup = program.Made.Count;

        async Task AssertTurnedAwayAsync(HttpMethod method, string path)
        {
            var ran = Requests(program).Count();
            var made = program.Made.Count;
            Assert.AreEqual(HttpStatusCode.Unauthorized, await SendAsync(host, method, path, token: null));
            Assert.AreEqual(HttpStatusCode.Unauthorized, await SendAsync(host, method, path, Token(Ada("Admin"), expired: true)));
            Assert.AreEqual(HttpStatusCode.Forbidden, await SendAsync(host, method, path, Token(Ada("Reader"))));
            Assert.AreEqual(made, program.Made.Count, "no program is made");
            Assert.AreEqual(ran, Requests(program).Count(), "nothing runs");
        }

        await AssertTurnedAwayAsync(HttpMethod.Post, "api/games/g1/new");
        Assert.AreEqual(HttpStatusCode.OK, await SendAsync(host, HttpMethod.Post, "api/games/g1/new", Token(Ada("Admin"))));
        Assert.AreEqual(madeAtStartup + 1, program.Made.Count, "the key's program");

        await AssertTurnedAwayAsync(HttpMethod.Get, "api/games/g1/state");
        Assert.AreEqual(HttpStatusCode.OK, await SendAsync(host, HttpMethod.Get, "api/games/g1/state", Token(Ada("Admin"))));
        Assert.AreEqual(madeAtStartup + 1, program.Made.Count, "the same program serves the key");
        Assert.HasCount(2, program.Made.Last().Invocations);
        Assert.IsTrue(program.Made.Last().Invocations.All(invocation => UserOf(invocation)["name"]!.GetValue<string>() == "Ada"), "its user is seen");
    }

    private async Task<HttpStatusCode> SendAsync(RDWebHostApplication host, HttpMethod method, string path, string? token)
    {
        using var message = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            message.Headers.Authorization = new("Bearer", token);
        }

        using var response = await host.Application.GetTestClient().SendAsync(message, TestContext.CancellationToken);
        return response.StatusCode;
    }

    [TestMethod]
    [DataRow("127.0.0.1", "", "https")]
    [DataRow("::1", "", "https")]
    [DataRow("10.0.0.5", "", "http")]
    [DataRow("10.0.0.5", "10.0.0.5", "https")]
    public async Task ForwardedProto_IsBelieved_FromLoopbackAndTheKnownProxiesOnly(string from, string knownProxies, string scheme)
    {
        var program = Program(Recorded([]), EntryPoint(), Orders([]));
        await using var host = await CreateAsync(program, $"--{RDWebHostApplication.KnownProxiesKey}", knownProxies);
        host.Application.MapGet("/probe", (HttpContext context) => context.Request.Scheme);
        await host.Application.StartAsync(TestContext.CancellationToken);

        var context = await host.Application.GetTestServer().SendAsync(request =>
        {
            request.Request.Method = "GET";
            request.Request.Path = "/probe";
            request.Request.Scheme = "http";
            request.Connection.RemoteIpAddress = IPAddress.Parse(from);
            request.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
            request.Request.Headers["X-Forwarded-Proto"] = "https";
        }, TestContext.CancellationToken);

        Assert.AreEqual(scheme, await new StreamReader(context.Response.Body).ReadToEndAsync(TestContext.CancellationToken));
    }

    // each configuration or program the host refuses, with the message that names why.
    [TestMethod]
    [DataRow("no kind")]
    [DataRow("unknown kind")]
    [DataRow("openid connect")]
    [DataRow("http authority")]
    [DataRow("no audiences")]
    [DataRow("no claims")]
    [DataRow("bad proxy")]
    [DataRow("named, not declared")]
    [DataRow("another kind")]
    [DataRow("declared, not named")]
    [DataRow("declared, no Program.Run")]
    [DataRow("no default scheme")]
    [DataRow("policy not added")]
    [DataRow("policy's scheme not named")]
    public async Task EachStartupError_NamesWhy_AndNoRequestIsServed(string why)
    {
        var section = "RDWeb:Authentication:Site";
        string[] args = why switch
        {
            "no kind" => [.. Scheme("Site").Skip(2)],
            "unknown kind" => [.. Scheme("Site"), $"--{section}:Kind", "Cookies"],
            "openid connect" => [.. Scheme("Site"), $"--{section}:Kind", "OpenIdConnect"],
            "http authority" => [.. Scheme("Site", "http://issuer.test/v2.0")],
            "no audiences" => [.. Scheme("Site"), $"--{section}:Audiences", " , "],
            "no claims" => [.. Scheme("Site"), $"--{section}:Claims", ""],
            "bad proxy" => [.. Scheme("Site"), $"--{RDWebHostApplication.KnownProxiesKey}", "10.0.0.5, proxy"],
            "named, not declared" => [],
            "no default scheme" => [.. Scheme("Site"), .. Scheme("Other", OtherIssuer)],
            _ => [.. Scheme("Site")],
        };
        var program = why switch
        {
            "named, not declared" => Program(Recorded(Site), EntryPoint(), Orders([])),
            "another kind" => Program(Recorded([("OpenIdConnect", "Site")]), EntryPoint(), Orders([])),
            "declared, not named" => Program(Recorded([]), EntryPoint(), Orders([])),
            "declared, no Program.Run" => Program(Recorded([]), Orders([])),
            "no default scheme" => Program(Recorded([("JwtBearer", "Site"), ("JwtBearer", "Other")]), EntryPoint(), Orders([RDWebAnnotations.Authorize])),
            "policy not added" => Program(Recorded(Site), EntryPoint(), Orders([$"{RDWebAnnotations.Authorize}:Admins"])),
            "policy's scheme not named" => Program(Recorded(Site, Policy("Admins", scheme: "Elsewhere")), EntryPoint(), Orders([])),
            _ => Program(Recorded(Site), EntryPoint(), Orders([])),
        };
        var expected = why switch
        {
            "no kind" => Format(RDWebResources.Authentication_KeyMissing, $"{section}:Kind", "Site"),
            "unknown kind" => Format(RDWebResources.Authentication_KindUnknown, $"{section}:Kind", "Cookies"),
            "openid connect" => Format(RDWebResources.Authentication_KindNotServed, "Site", "OpenIdConnect"),
            "http authority" => Format(RDWebResources.Authentication_AuthorityNotHttps, $"{section}:Authority", "http://issuer.test/v2.0"),
            "no audiences" => Format(RDWebResources.Authentication_KeyMissing, $"{section}:Audiences", "Site"),
            "no claims" => Format(RDWebResources.Authentication_KeyMissing, $"{section}:Claims", "Site"),
            "bad proxy" => Format(RDWebResources.Hosting_KnownProxyInvalid, RDWebHostApplication.KnownProxiesKey, "proxy"),
            "named, not declared" => Format(RDWebResources.Startup_SchemeNotDeclared, "Site", RDWebAuthentication.Section),
            "another kind" => Format(RDWebResources.Startup_SchemeOfAnotherKind, "Site", "OpenIdConnect", "JwtBearer"),
            "declared, not named" or "declared, no Program.Run" => Format(RDWebResources.Startup_SchemeNotNamed, "Site"),
            "no default scheme" => Format(RDWebResources.Startup_NoDefaultScheme, "Orders.GetOrder"),
            "policy not added" => Format(RDWebResources.Startup_PolicyNotAdded, "Orders.GetOrder", "Admins"),
            _ => Format(RDWebResources.Startup_PolicySchemeNotNamed, "Admins", "Elsewhere"),
        };

        var exception = await Assert.ThrowsExactlyAsync<RDWebStartupException>(() => CreateAsync(program, args));

        Assert.AreEqual(expected, exception.Message);
        Assert.IsEmpty(Requests(program), "no request ran");
        Assert.IsLessThanOrEqualTo(1, program.Made.Count, "the pool made no machine: at most Program.Run's");
    }

    // '@Authorize Admins is '@Authorize("Admins"), and an argument past the policy is a comment: '@Authorize("Admins", "Editors") is the Admins policy, and
    // Editors, which Program.Run does not add, is not read.
    [TestMethod]
    [DataRow("a name", "Reader", HttpStatusCode.Forbidden)]
    [DataRow("a name", "Admin", HttpStatusCode.OK)]
    [DataRow("a policy and more", "Reader", HttpStatusCode.Forbidden)]
    [DataRow("a policy and more", "Admin", HttpStatusCode.OK)]
    public async Task AnAuthorizeWrittenAsAName_OrWithMoreArguments_RequiresItsOnePolicy(string written, string role, HttpStatusCode expected)
    {
        var orders = ModuleDocument.Standard("Orders").Annotation(RDWebAnnotations.Controller, "api/orders");
        orders = written == "a name"
            ? orders.AnnotationWithName(RDWebAnnotations.Authorize, "Admins")
            : orders.Annotation(RDWebAnnotations.Authorize, "Admins", "Editors");
        var program = Program(Recorded(Site, Policy("Admins", role: "Admin")), EntryPoint(),
            orders.Blank().Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long")));
        await using var host = await StartedAsync(program, Scheme("Site"));

        var status = await GetAsync(host, "api/orders/7", Token(Ada(role)));

        Assert.AreEqual(expected, status);
    }

    // each annotation the host reads that the SDK finds wrong against its declaration (an argument missing, a number where text is, a word left over):
    // the host refuses to start, naming the annotation, where it is written and how it differs. Each document says its lines.
    [TestMethod]
    [DataRow("a key left out")]
    [DataRow("a key written as a number")]
    [DataRow("a policy written as a number")]
    [DataRow("a service named by a number")]
    [DataRow("a word left over")]
    [DataRow("a factory left out")]
    public async Task AnAnnotationWhoseArgumentsDoNotMatchItsDeclaration_IsAStartupError_NamingWhereAndHow(string why)
    {
        static ModuleDocument Games(ModuleDocument controller)
            => controller.Blank().Member("Start", MemberKind.Function, [(RDWebAnnotations.NewMachine, []), (RDWebAnnotations.HttpPost, ["new"])]);

        var (module, expected) = why switch
        {
            // 0 '@Controller; 1 '@KeptMachine; 2 blank; 3 '@NewMachine; 4 '@HttpPost; 5 Start.
            "a key left out" => (Games(ModuleDocument.Standard("Games").Annotation(RDWebAnnotations.Controller, "api/games/{game}")
                    .Annotation(RDWebAnnotations.KeptMachine)),
                Format(RDWebResources.Startup_AnnotationArguments, RDWebAnnotations.KeptMachine, "Games", 2,
                    Format(RDWebResources.Annotation_ArgumentMissing, "Key"))),
            // 0 '@Controller; 1 '@KeptMachine 42; 2 blank; 3 '@NewMachine; 4 '@HttpPost; 5 Start.
            "a key written as a number" => (Games(ModuleDocument.Standard("Games").Annotation(RDWebAnnotations.Controller, "api/games/{game}")
                    .AnnotationWithNumber(RDWebAnnotations.KeptMachine, 42)),
                Format(RDWebResources.Startup_AnnotationArguments, RDWebAnnotations.KeptMachine, "Games", 2,
                    Format(RDWebResources.Annotation_ArgumentOfWrongKind, "Key", "Text"))),
            // 0 '@Controller; 1 blank; 2 '@Authorize 5; 3 '@HttpGet; 4 GetOrder.
            "a policy written as a number" => (ModuleDocument.Standard("Orders").Annotation(RDWebAnnotations.Controller, "api/orders").Blank()
                    .AnnotationWithNumber(RDWebAnnotations.Authorize, 5)
                    .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long")),
                Format(RDWebResources.Startup_AnnotationArguments, RDWebAnnotations.Authorize, "Orders.GetOrder", 3,
                    Format(RDWebResources.Annotation_ArgumentOfWrongKind, "Policy", "Text"))),
            // 0 '@Controller; 1 blank; 2 '@AllowAnonymous temporary; 3 '@HttpGet; 4 GetOrder.
            "a word left over" => (ModuleDocument.Standard("Orders").Annotation(RDWebAnnotations.Controller, "api/orders").Blank()
                    .AnnotationWithName(RDWebAnnotations.AllowAnonymous, "temporary")
                    .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long")),
                Format(RDWebResources.Startup_AnnotationArguments, RDWebAnnotations.AllowAnonymous, "Orders.GetOrder", 3,
                    RDWebResources.Annotation_LeftoverText)),
            // 0 the class header; 1 '@Service 7.
            "a service named by a number" => (ModuleDocument.Class("Clock").AnnotationWithNumber(RDWebAnnotations.Service, 7).Function("Now"),
                Format(RDWebResources.Startup_AnnotationArguments, RDWebAnnotations.Service, "Clock", 2,
                    Format(RDWebResources.Annotation_ArgumentOfWrongKind, "Name", "Text"))),
            // 0 the class header; 1 VB_PredeclaredId; 2 '@Controller; 3 '@ControllerFactory; 4 blank; 5 Create; 7 '@HttpGet; 8 GetOrder.
            _ => (ModuleDocument.Class("OrdersController").Predeclared().Annotation(RDWebAnnotations.Controller, "api/orders")
                    .Annotation(RDWebAnnotations.ControllerFactory).Blank().Function("Create")
                    .Member("GetOrder", MemberKind.Function, [(RDWebAnnotations.HttpGet, ["{id}"])], new ModuleDocument.Parameter("id", "Long")),
                Format(RDWebResources.Startup_AnnotationArguments, RDWebAnnotations.ControllerFactory, "OrdersController", 4,
                    Format(RDWebResources.Annotation_ArgumentMissing, "Factory"))),
        };
        var program = Program(Recorded(Site, Policy("Admins", role: "Admin")), EntryPoint(), module);

        var exception = await Assert.ThrowsExactlyAsync<RDWebStartupException>(() => CreateAsync(program, Scheme("Site")));

        Assert.AreEqual(expected, exception.Message);
        Assert.IsEmpty(program.Made, "nothing ran: not even Program.Run, since the annotations are read first");
    }

    private static string Format(string format, params object[] arguments) => string.Format(CultureInfo.CurrentUICulture, format, arguments);
}
