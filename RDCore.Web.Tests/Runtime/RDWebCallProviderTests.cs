using Microsoft.AspNetCore.Http;
using NSubstitute;
using RDCore.SDK.Extensibility.Libraries;
using RDCore.SDK.Model.Errors;
using RDCore.SDK.Model.Source;
using RDCore.SDK.Model.Symbols;
using RDCore.SDK.Model.Symbols.Abstract;
using RDCore.SDK.Model.Types;
using RDCore.SDK.Model.Types.Abstract;
using RDCore.SDK.Model.Types.Complex;
using RDCore.SDK.Model.Values;
using RDCore.SDK.Model.Values.Abstract;
using RDCore.SDK.Model.Values.Bindings;
using RDCore.SDK.Model.Values.Intrinsic;
using RDCore.SDK.Model.Values.Runtime;
using RDCore.SDK.Runtime.Abstract.Execution;
using RDCore.SDK.Runtime.Libraries;
using RDCore.SDK.Runtime.Shared;
using RDCore.Web.Hosting;
using RDCore.Web.Runtime;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Runtime;

/// <summary>
/// The RDWeb library, as the environment host runs its calls: each member of <c>Results</c>, <c>Requests</c> and <c>Startup</c>, and of the objects they
/// make, called as RD-VBA calls it, with the members the platform reads from the extension's <c>Symbols/RDWeb.json</c>.
/// </summary>
[TestClass]
public sealed class RDWebCallProviderTests
{
    private static readonly LibraryDescription Description
        = LibraryJson.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Symbols", "RDWeb.json")));

    // the library's members as the platform reads them from the extension's description, by their key (Library.Owner.Member/kind).
    private static readonly IReadOnlyDictionary<string, VBTypeMemberSymbol> Members = new LibrarySymbolReader(new Uri("file:///c:/workspace/"), Environment.Is64BitProcess)
        .Read([Description])
        .SelectMany(symbol => symbol is VBClassModuleSymbol { Members: var members } ? [.. members] : new[] { symbol })
        .OfType<VBTypeMemberSymbol>()
        .Where(member => member.GetProperty(SymbolProperties.ExternalTarget) is not null)
        .ToDictionary(member => member.GetProperty(SymbolProperties.ExternalTarget)!, StringComparer.OrdinalIgnoreCase);

    private static readonly SourceLocation CallSite = new(new Uri("file:///c:/workspace/OrdersController.cls"), new SourceRange(9, 4, 9, 40));

    // the library's runtime, as a session gives it: one object of a class of the library for each handle, by reference, and what each object holds. Its
    // let-coercion is never needed: the calls here pass each argument as its parameter's type.
    private sealed class LibraryRuntime : IExtensionRuntime
    {
        private readonly Dictionary<object, VBRuntimeObjectId> _objects = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<VBRuntimeObjectId, (object Handle, string ClassName)> _handles = [];

        // each value held, with the handle of the object that holds it.
        public List<(object Holder, VBTypedValue Value)> Held { get; } = [];

        public bool TryClassOf(VBRuntimeObjectId identity, [NotNullWhen(true)] out string? className)
        {
            className = _handles.TryGetValue(identity, out var bound) ? bound.ClassName : null;
            return className is not null;
        }

        public object HandleOf(VBRuntimeObjectId identity) => _handles[identity].Handle;

        public VBObjectValue Wrap(object handle, string className, Action<object>? released = null)
        {
            if (!Description.Classes.Any(declared => declared.Name.Equals(className, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException($"'{className}' is not a class of the library.", nameof(className));
            }

            if (!_objects.TryGetValue(handle, out var identity))
            {
                identity = new VBRuntimeObjectId();
                _objects[handle] = identity;
                _handles[identity] = (handle, className);
            }

            return new VBObjectValue(identity);
        }

        public bool TryUnwrap<T>(IRuntimeValue value, [NotNullWhen(true)] out T? handle) where T : class
        {
            handle = value is IRuntimeValue<VBRuntimeObjectId> { StoredValue: var identity } && _handles.TryGetValue(identity, out var bound)
                ? bound.Handle as T
                : null;
            return handle is not null;
        }

        public VBTypedValue Hold(object handle, VBTypedValue value)
        {
            Assert.IsTrue(_objects.ContainsKey(handle), "an object holds a value once it is made");
            while (value is VBVariantValue variant)
            {
                value = variant.TypedValue;
            }

            Held.Add((handle, value));
            return value;
        }

        public RuntimeSemanticsEvaluationResult Error(int number, SourceLocation location, string verbose)
            => RuntimeSemanticsEvaluationResult.Error(new VBRuntimeErrorInfo(number, location, $"error {number}", verbose));

        public RuntimeSemanticsEvaluationResult Error(int number, string? description, string? source, SourceLocation location, string verbose)
            => throw new AssertFailedException("the library raises no error of its own");

        public IExtensionJson Json => throw new AssertFailedException("the library converts no JSON value");

        public IExtensionComparison Compare => throw new AssertFailedException("the library compares nothing");

        public RuntimeSemanticsEvaluationResult LetCoerce(VBTypedValue value, VBType type)
            => throw new AssertFailedException($"the library let-coerced a {value.TypeInfo.Name} to {type.Name}");

        public void Report(string kind, string? message, SourceLocation callSite) => throw new AssertFailedException("the library reports nothing");
    }

    private readonly LibraryRuntime _runtime = new();
    private IExternalCallProvider _provider = null!;

    [TestInitialize]
    public void Initialize() => _provider = new RDWebLibraryFactory().Create(Substitute.For<IRuntimeSession>(), _runtime);

    private static IRuntimeValue S(string value) => new VBStringValue(value).RuntimeValue;

    private static IRuntimeValue L(int value) => new VBLongValue(value).RuntimeValue;

    private static IRuntimeValue O(VBRuntimeObjectId value) => new VBObjectValue(value).RuntimeValue;

    // a Variant parameter's argument, as the caller passes it: let-coerced ByVal to a Variant (MS-VBAL §5.3.1.11).
    private static IRuntimeValue V(VBTypedValue value) => new VBVariantValue(value).RuntimeValue;

    // RD-VBA's call of the member that key names, with the arguments in the order of its parameters (a class member's receiver first).
    private RuntimeSemanticsEvaluationResult Call(string key, params IRuntimeValue[] arguments)
    {
        var request = new ExternalCallRequest(Members[key], arguments, CallSite);
        Assert.IsTrue(_provider.CanDispatch(request), $"the library answers {key}");
        return _provider.Dispatch(request, Substitute.For<IRuntimeSymbolResolver>());
    }

    private VBTypedValue Value(string key, params IRuntimeValue[] arguments)
    {
        var result = Call(key, arguments);
        Assert.IsTrue(result.IsSuccess, $"{key} completes: {result.ErrorInfo?.Description}");
        return result.Result!;
    }

    // an object a call returns: one of the library's own, of the class its member declares it returns.
    private VBRuntimeObjectId ObjectOf(string key, params IRuntimeValue[] arguments)
    {
        var value = (VBObjectValue)Value(key, arguments);
        Assert.IsTrue(_runtime.TryClassOf(value.Value, out var className), $"what {key} returns is an object of the library's");
        Assert.AreEqual(DeclaredClassOf(Members[key]), className, true, $"what {key} returns is of the class it declares");
        return value.Value;
    }

    // the class a member declares it returns, which may be a class read after it, resolved by its name when it is used.
    private static string DeclaredClassOf(VBTypeMemberSymbol member) => member.ResolvedType switch
    {
        VBClassType { Symbol.Name: var name } => name,
        VBUnresolvedType { DeclaredName: var name } => name[(name.LastIndexOf('.') + 1)..],
        var type => throw new AssertFailedException($"{member.Name} returns a {type.Name}, not an object"),
    };

    private string StringOf(string key, params IRuntimeValue[] arguments) => ((VBStringValue)Value(key, arguments)).Value;

    private int LongOf(string key, params IRuntimeValue[] arguments) => ((VBLongValue)Value(key, arguments)).Value;

    private bool BooleanOf(string key, params IRuntimeValue[] arguments) => ((VBBooleanValue)Value(key, arguments)).Value.StoredValue != 0;

    private void IsError5(string key, params IRuntimeValue[] arguments)
    {
        var result = Call(key, arguments);
        Assert.IsTrue(result.IsError, $"{key} raises an error");
        Assert.AreEqual(5, result.ErrorInfo!.ErrorId, "error 5, Invalid procedure call or argument");
        Assert.AreEqual(CallSite, ((VBRuntimeErrorInfo)result.ErrorInfo).Location, "at the call");
    }

    // a result's status, location, detail and body.
    private (int Status, string Location, string Detail, VBTypedValue Body) Parts(VBRuntimeObjectId result)
        => (LongOf("RDWeb.Result.StatusCode/get", O(result)), StringOf("RDWeb.Result.Location/get", O(result)),
            StringOf("RDWeb.Result.Detail/get", O(result)), Value("RDWeb.Result.Body/get", O(result)));

    [TestMethod]
    [DataRow("NoContent", 204, DisplayName = "NoContent")]
    [DataRow("Forbid", 403, DisplayName = "Forbid")]
    [DataRow("NotFound", 404, DisplayName = "NotFound")]
    [DataRow("BadRequest", 400, DisplayName = "BadRequest, with no detail")]
    [DataRow("Ok", 200, DisplayName = "Ok, with no value")]
    public void EachResult_HasItsStatus_AndNoLocationDetailOrBody_WhenGivenNone(string function, int status)
    {
        var (code, location, detail, body) = Parts(ObjectOf($"RDWeb.Results.{function}/method"));

        Assert.AreEqual(status, code);
        Assert.AreEqual(string.Empty, location);
        Assert.AreEqual(string.Empty, detail);
        Assert.IsInstanceOfType<VBEmptyValue>(body, "a result with no body has Empty");
    }

    [TestMethod]
    public void ACreated_HasItsLocationAndBody_ARedirectItsLocation_AndABadRequestItsDetail()
    {
        var created = Parts(ObjectOf("RDWeb.Results.Created/method", S("/api/orders/8"), V(new VBLongValue(8))));
        var redirect = Parts(ObjectOf("RDWeb.Results.Redirect/method", S("/login")));
        var badRequest = Parts(ObjectOf("RDWeb.Results.BadRequest/method", S("The quantity is negative.")));

        Assert.AreEqual((201, "/api/orders/8", 8), (created.Status, created.Location, ((VBLongValue)created.Body).Value));
        Assert.AreEqual((302, "/login"), (redirect.Status, redirect.Location));
        Assert.AreEqual((400, "The quantity is negative."), (badRequest.Status, badRequest.Detail));
    }

    [TestMethod]
    [DataRow(404, "No order 7.", "No order 7.", null, DisplayName = "a 4xx: its message is the detail")]
    [DataRow(503, "Down.", "Down.", null, DisplayName = "a 5xx: its message is the detail")]
    [DataRow(202, "Queued.", "", "Queued.", DisplayName = "any other: its message is the body")]
    [DataRow(299, "", "", null, DisplayName = "any other, with no message: no body")]
    [DataRow(100, "", "", null, DisplayName = "the least code")]
    [DataRow(599, "", "", null, DisplayName = "the greatest code")]
    public void AStatus_HasItsCode_ItsMessageTheDetailOfAnErrorAndTheBodyOfAnyOther(int code, string message, string detail, string? body)
    {
        var (status, _, given, answered) = Parts(ObjectOf("RDWeb.Results.Status/method", L(code), S(message)));

        Assert.AreEqual(code, status);
        Assert.AreEqual(detail, given);
        Assert.AreEqual(body, (answered as VBStringValue)?.Value, "the body is the message, or Empty");
    }

    [TestMethod]
    [DataRow(99, DisplayName = "below 100")]
    [DataRow(600, DisplayName = "above 599")]
    [DataRow(0, DisplayName = "0")]
    [DataRow(-404, DisplayName = "a negative code")]
    public void AStatusOutsideTheHttpCodes_IsError5(int code) => IsError5("RDWeb.Results.Status/method", L(code), S("x"));

    [TestMethod]
    public void ACreatedWithNoLocation_OrARedirectWithNoUrl_IsError5()
    {
        IsError5("RDWeb.Results.Created/method", S(string.Empty));
        IsError5("RDWeb.Results.Redirect/method", S(string.Empty));
    }

    [TestMethod]
    public void AResult_IsAnsweredAsOne_WithItsParts()
    {
        var result = ObjectOf("RDWeb.Results.Created/method", S("/api/orders/8"), V(new VBStringValue("made")));

        var response = ObjectOf("RDWeb.Requests.ResponseOf/method", V(new VBObjectValue(result)));

        Assert.IsTrue(BooleanOf("RDWeb.Response.IsResult/get", O(response)));
        Assert.AreEqual(201, LongOf("RDWeb.Response.StatusCode/get", O(response)));
        Assert.AreEqual("/api/orders/8", StringOf("RDWeb.Response.Location/get", O(response)));
        Assert.AreEqual("made", ((VBStringValue)Value("RDWeb.Response.Body/get", O(response))).Value);
    }

    [TestMethod]
    public void AnyOtherValue_IsAnsweredAsItsBody()
    {
        var response = ObjectOf("RDWeb.Requests.ResponseOf/method", V(new VBStringValue("order 7")));

        Assert.IsFalse(BooleanOf("RDWeb.Response.IsResult/get", O(response)));
        Assert.AreEqual("order 7", ((VBStringValue)Value("RDWeb.Response.Body/get", O(response))).Value);
    }

    // the body is held for the object that keeps it, and goes with it: a result's for the result, and a response's, a result's body, for the response.
    [TestMethod]
    public void AnObjectABodyIs_IsHeldForTheResult_AndForItsResponse()
    {
        var order = new VBRuntimeObjectId();

        var result = ObjectOf("RDWeb.Results.Ok/method", V(new VBObjectValue(order)));
        var response = ObjectOf("RDWeb.Requests.ResponseOf/method", V(new VBObjectValue(result)));

        Assert.AreEqual(order, ((VBObjectValue)Value("RDWeb.Result.Body/get", O(result))).Value, "the body is the object");
        Assert.AreEqual(order, ((VBObjectValue)Value("RDWeb.Response.Body/get", O(response))).Value, "the response's body is the result's");
        CollectionAssert.AreEqual(new[] { _runtime.HandleOf(result), _runtime.HandleOf(response) }, _runtime.Held.Select(held => held.Holder).ToArray());
        Assert.IsTrue(_runtime.Held.All(held => held.Value is VBObjectValue { Value: var value } && value.Equals(order)), "each holds the order");
    }

    [TestMethod]
    public void AMemberAnObjectDoesNotHave_IsError438()
    {
        var context = ObjectOf("RDWeb.Requests.ContextOf/method", S(Request()));

        var result = Call("RDWeb.Result.StatusCode/get", O(context));

        Assert.AreEqual(438, result.ErrorInfo!.ErrorId, "error 438, Object doesn't support this property or method");
    }

    // the request as the host writes it (RDWebRequests.RequestOf).
    private static string Request(JsonNode? user = null) => new JsonObject
    {
        ["method"] = "POST",
        ["path"] = "/api/orders/12",
        ["headers"] = new JsonObject { ["Content-Type"] = "application/json", ["X-Client"] = "tests, again" },
        ["user"] = user,
    }.ToJsonString();

    [TestMethod]
    public void TheContext_HasTheRequestsMethodPath_AndHeadersByNameInAnyCase()
    {
        var context = ObjectOf("RDWeb.Requests.ContextOf/method", S(Request()));

        Assert.AreEqual("POST", StringOf("RDWeb.RequestContext.Method/get", O(context)));
        Assert.AreEqual("/api/orders/12", StringOf("RDWeb.RequestContext.Path/get", O(context)));
        Assert.AreEqual("application/json", StringOf("RDWeb.RequestContext.Header/method", O(context), S("content-type")));
        Assert.AreEqual("tests, again", StringOf("RDWeb.RequestContext.Header/method", O(context), S("X-CLIENT")));
        Assert.AreEqual(string.Empty, StringOf("RDWeb.RequestContext.Header/method", O(context), S("Accept")), "an absent header is empty");
    }

    [TestMethod]
    public void TheUser_HasTheClaimsTheHostGave_AndIsOneObject()
    {
        var context = ObjectOf("RDWeb.Requests.ContextOf/method", S(Request(new JsonObject
        {
            ["isAuthenticated"] = true,
            ["name"] = "ada",
            ["claims"] = new JsonArray(
                new JsonObject { ["type"] = "email", ["value"] = "ada@example.com" },
                new JsonObject { ["type"] = "email", ["value"] = "second@example.com" }),
        })));

        var user = ObjectOf("RDWeb.RequestContext.User/get", O(context));

        Assert.AreEqual(user, ObjectOf("RDWeb.RequestContext.User/get", O(context)), "the context's user is the same object each time (Is)");
        Assert.IsTrue(BooleanOf("RDWeb.ClaimsUser.IsAuthenticated/get", O(user)));
        Assert.AreEqual("ada", StringOf("RDWeb.ClaimsUser.Name/get", O(user)));
        Assert.AreEqual("ada@example.com", StringOf("RDWeb.ClaimsUser.Claim/method", O(user), S("email")), "the first claim of the type");
        Assert.AreEqual(string.Empty, StringOf("RDWeb.ClaimsUser.Claim/method", O(user), S("Email")), "claim types are case-sensitive");
    }

    // IsInRole answers what ASP.NET Core's ClaimsPrincipal.IsInRole answers for the request's user, which is what a policy's role reads: a claim of an
    // identity's own role claim type (in any case), whose value is the role (case-sensitive). Neither role nor roles is a role type of its own.
    [TestMethod]
    public void IsInRole_ReadsTheUsersRoles_AsTheHostsUserIsInRoleReadsThem()
    {
        var signedIn = new ClaimsIdentity(
            [
                new Claim("roles", "Admin"), new Claim("ROLES", "Reader"), new Claim("role", "Other"), new Claim(ClaimTypes.Role, "Mapped"),
                new Claim("email", "ada@example.com"),
            ], "Bearer", "name", "roles");
        var unmapped = new ClaimsIdentity([new Claim(ClaimTypes.Role, "Guest"), new Claim("roles", "Elsewhere")]);
        var principal = new ClaimsPrincipal([signedIn, unmapped]);
        var request = new DefaultHttpContext { User = principal };
        var user = ObjectOf("RDWeb.RequestContext.User/get",
            O(ObjectOf("RDWeb.Requests.ContextOf/method",
                S(RDWebRequests.RequestOf(request, new Dictionary<string, FrozenSet<string>>(), anonymous: false).ToJsonString()))));

        string[] candidates = ["Admin", "admin", "Reader", "Other", "Mapped", "Guest", "Elsewhere", "ada@example.com", "roles", ""];
        var answers = candidates.Select(role => (role, BooleanOf("RDWeb.ClaimsUser.IsInRole/method", O(user), S(role)))).ToArray();

        CollectionAssert.AreEqual(candidates.Select(role => (role, principal.IsInRole(role))).ToArray(), answers);
        CollectionAssert.AreEqual(new[] { "Admin", "Reader", "Guest" }, answers.Where(answer => answer.Item2).Select(answer => answer.role).ToArray(),
            "the rows have roles to find and roles not to find");
    }

    [TestMethod]
    public void ARequestWithNoUser_IsNotAuthenticated_AndHasNoClaim()
    {
        var user = ObjectOf("RDWeb.RequestContext.User/get", O(ObjectOf("RDWeb.Requests.ContextOf/method", S(Request()))));

        Assert.IsFalse(BooleanOf("RDWeb.ClaimsUser.IsAuthenticated/get", O(user)));
        Assert.AreEqual(string.Empty, StringOf("RDWeb.ClaimsUser.Name/get", O(user)));
        Assert.AreEqual(string.Empty, StringOf("RDWeb.ClaimsUser.Claim/method", O(user), S("email")));
        Assert.IsFalse(BooleanOf("RDWeb.ClaimsUser.IsInRole/method", O(user), S("role")));
    }

    private VBRuntimeObjectId Builder(JsonObject? configuration = null)
        => ObjectOf("RDWeb.Startup.CreateBuilder/method", S((configuration ?? []).ToJsonString()));

    private JsonObject RecordedBy(VBRuntimeObjectId builder) => JsonNode.Parse(StringOf("RDWeb.Startup.Recorded/method", O(builder)))!.AsObject();

    [TestMethod]
    public void ServicesSchemesPoliciesAndFilters_AreRecorded_EachInTheOrderItWasAdded()
    {
        var builder = Builder();
        var services = ObjectOf("RDWeb.WebApplicationBuilder.Services/get", O(builder));
        var authentication = ObjectOf("RDWeb.WebApplicationBuilder.Authentication/get", O(builder));
        var authorization = ObjectOf("RDWeb.WebApplicationBuilder.Authorization/get", O(builder));

        Value("RDWeb.ServiceCollection.AddSingleton/method", O(services), S("IClock"), S("Services.MakeClock"));
        Value("RDWeb.ServiceCollection.AddTransient/method", O(services), S("IAudit"), S("Services.MakeAudit"));
        Value("RDWeb.ServiceCollection.AddScoped/method", O(services), S("IOrders"), S("Services.MakeOrders"));
        Value("RDWeb.AuthenticationBuilder.OpenIdConnect/method", O(authentication), S("Default"));
        Value("RDWeb.AuthenticationBuilder.JwtBearer/method", O(authentication), S("Partners"));
        Value("RDWeb.AuthorizationBuilder.AddPolicy/method", O(authorization), S("Admins"), S("Admin"), S(string.Empty), S(string.Empty), S(string.Empty));
        Value("RDWeb.AuthorizationBuilder.AddPolicy/method", O(authorization), S("Staff"), S(string.Empty), S("department"), S("Sales"), S(string.Empty));
        Value("RDWeb.AuthorizationBuilder.AddPolicy/method", O(authorization), S("FromPartners"), S(string.Empty), S(string.Empty), S(string.Empty),
            S("Partners"));
        Value("RDWeb.WebApplicationBuilder.UseFilter/method", O(builder), S("Filters.Audit"));
        Value("RDWeb.WebApplicationBuilder.UseFilter/method", O(builder), S("Filters.Limit"));

        var recorded = RecordedBy(builder);

        Assert.AreEqual(
            """[{"name":"IClock","lifetime":"Singleton","factory":"Services.MakeClock"},"""
            + """{"name":"IAudit","lifetime":"Transient","factory":"Services.MakeAudit"},"""
            + """{"name":"IOrders","lifetime":"Scoped","factory":"Services.MakeOrders"}]""", recorded["services"]!.ToJsonString());
        Assert.AreEqual("""[{"scheme":"OpenIdConnect","name":"Default"},{"scheme":"JwtBearer","name":"Partners"}]""",
            recorded["authentication"]!.ToJsonString());
        Assert.AreEqual("""[{"name":"Admins","requiredRole":"Admin","requiredClaim":"","claimValue":"","scheme":""},"""
            + """{"name":"Staff","requiredRole":"","requiredClaim":"department","claimValue":"Sales","scheme":""},"""
            + """{"name":"FromPartners","requiredRole":"","requiredClaim":"","claimValue":"","scheme":"Partners"}]""", recorded["policies"]!.ToJsonString());
        Assert.AreEqual("""["Filters.Audit","Filters.Limit"]""", recorded["filters"]!.ToJsonString());
        Assert.AreEqual(services, ObjectOf("RDWeb.WebApplicationBuilder.Services/get", O(builder)), "the builder's services are one object");
    }

    [TestMethod]
    public void ABuilderThatRecordsNothing_RecordsEmptyLists()
        => Assert.AreEqual("""{"services":[],"authentication":[],"policies":[],"filters":[]}""", RecordedBy(Builder()).ToJsonString());

    [TestMethod]
    [DataRow("", "Services.MakeClock", DisplayName = "no name")]
    [DataRow("IClock", "", DisplayName = "no factory")]
    public void AServiceWithNoNameOrNoFactory_IsError5(string name, string factory)
        => IsError5("RDWeb.ServiceCollection.AddScoped/method", O(ObjectOf("RDWeb.WebApplicationBuilder.Services/get", O(Builder()))), S(name), S(factory));

    [TestMethod]
    [DataRow("", "Admin", "", "", "", DisplayName = "no name")]
    [DataRow("Admins", "", "", "", "", DisplayName = "neither a role, a claim nor a scheme")]
    [DataRow("Staff", "Admin", "", "Sales", "Partners", DisplayName = "a claim value without its claim")]
    public void APolicyItCannotMeet_IsError5(string name, string role, string claim, string value, string scheme)
        => IsError5("RDWeb.AuthorizationBuilder.AddPolicy/method", O(ObjectOf("RDWeb.WebApplicationBuilder.Authorization/get", O(Builder()))),
            S(name), S(role), S(claim), S(value), S(scheme));

    [TestMethod]
    public void AFilterOrASchemeWithNoName_IsError5()
    {
        var builder = Builder();
        IsError5("RDWeb.WebApplicationBuilder.UseFilter/method", O(builder), S(string.Empty));
        IsError5("RDWeb.AuthenticationBuilder.JwtBearer/method", O(ObjectOf("RDWeb.WebApplicationBuilder.Authentication/get", O(builder))), S(string.Empty));
    }

    [TestMethod]
    public void TheConfiguration_ReadsAKeyInAnyCase_AndIsEmptyForAKeyItHasNot()
    {
        var configuration = ObjectOf("RDWeb.WebApplicationBuilder.Configuration/get", O(Builder(new JsonObject { ["RDWeb:App:Name"] = "Orders" })));

        Assert.AreEqual("Orders", ((VBStringValue)Value("RDWeb.Configuration.Item/get", O(configuration), S("rdweb:app:name"))).Value);
        Assert.IsInstanceOfType<VBEmptyValue>(Value("RDWeb.Configuration.Item/get", O(configuration), S("RDWeb:App:Port")));
    }

    [TestMethod]
    public void ACallOfAnotherLibrary_IsNotTheLibrarys()
    {
        var member = (VBTypeMemberSymbol)Members["RDWeb.Results.Ok/method"].With(SymbolProperties.ExternalTarget, "RDTest.Assert.IsTrue/method");
        var request = new ExternalCallRequest(member, [], CallSite);

        Assert.IsFalse(_provider.CanDispatch(request));
    }
}
