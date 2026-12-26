using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Npgsql;
using NSubstitute;
using RDCore.SDK.Extensibility.Libraries;
using RDCore.SDK.Model.Errors;
using RDCore.SDK.Model.Errors.Abstract;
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
using RDCore.SDK.Platform.Protocol;
using RDCore.SDK.Runtime.Abstract.Execution;
using RDCore.SDK.Runtime.Hosting;
using RDCore.SDK.Runtime.Libraries;
using RDCore.SDK.Runtime.Shared;
using RDCore.SDK.Semantics;
using RDCore.Web.Endpoints;
using RDCore.Web.Host;
using RDCore.Web.Hosting;
using RDCore.Web.Runtime;
using RDCore.Web.Runtime.Data;
using RDCore.Web.Runtime.Http;
using RDCore.Web.Tests.Host;
using RDCore.Web.Tests.Runtime.Data;
using RDCore.Web.Tests.Runtime.Http;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Net;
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

    // the library's runtime, as a session gives it: one object of a class of the library for each handle, by reference, and what each object holds. The
    // calls here pass each argument as its parameter's type, so it let-coerces nothing, unless a test says what the coercion gives (Coerced).
    private sealed class LibraryRuntime : IExtensionRuntime, IExtensionJson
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

        // the source of each error of the library's own, by its number.
        public Dictionary<int, string?> Sources { get; } = [];

        public RuntimeSemanticsEvaluationResult Error(int number, string? description, string? source, SourceLocation location, string verbose)
        {
            Sources[number] = source;
            return RuntimeSemanticsEvaluationResult.Error(new VBRuntimeErrorInfo(number, location, description ?? $"error {number}", verbose));
        }

        public IExtensionJson Json => this;

        // a column's value, converted as the platform converts JSON: here, the JSON's text as a String, and <null> for no value.
        public RuntimeSemanticsEvaluationResult FromJson(JsonNode? json, VBType declared, SourceLocation site)
        {
            Assert.AreEqual(VBVariantType.TypeInfo, declared, "a column is read as a Variant");
            return RuntimeSemanticsEvaluationResult.Success(new VBStringValue(json?.ToJsonString() ?? "<null>"));
        }

        public RuntimeSemanticsEvaluationResult FromJson(JsonNode? json, VBObjectValue into, VBTypedValue? options, SourceLocation site)
            => throw new AssertFailedException("the library fills no object");

        // the program's objects: the JSON the platform reads of each, or the error that reading it raises.
        public Dictionary<VBRuntimeObjectId, (JsonNode? Json, IVBRaisableError? Error)> Given { get; } = [];

        public IVBRaisableError? ToJson(VBTypedValue value, bool typedLeaves, SourceLocation site, out JsonNode? json)
        {
            Assert.IsTrue(typedLeaves, "each value keeps its type");
            Assert.AreEqual(CallSite, site, "an error is raised at the call");
            var (read, error) = value is VBObjectValue given && !given.IsNothing() ? Given[given.Value] : (null, null);
            json = read;
            return error;
        }

        public IExtensionComparison Compare => throw new AssertFailedException("the library compares nothing");

        public RuntimeSemanticsEvaluationResult? Coerced { get; set; }

        public RuntimeSemanticsEvaluationResult LetCoerce(VBTypedValue value, VBType type)
            => Coerced ?? throw new AssertFailedException($"the library let-coerced a {value.TypeInfo.Name} to {type.Name}");

        public void Report(string kind, string? message, SourceLocation callSite) => throw new AssertFailedException("the library reports nothing");
    }

    private readonly LibraryRuntime _runtime = new();
    private readonly IRuntimeSession _session = Substitute.For<IRuntimeSession>();
    private readonly Dictionary<VBRuntimeObjectId, IObjectInstance> _instances = [];
    // the object each class of the program holds in its default instance variable, by the class's name; its address is its place in this list.
    private readonly List<(string Name, VBRuntimeObjectId Held)> _defaultInstances = [];
    private IExternalCallProvider _provider = null!;
    private RDWebLibraryFactory _factory = null!;

    // the HTTP client's server, in memory: what it answers, and what it was sent. Nothing is sent unless a test answers.
    private Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> _answer = (_, _) => throw new AssertFailedException("nothing is sent");
    private FakeHttpHandler _server = null!;

    // the keys of the members each test called, so that a test can tell that it called every member of a class.
    private readonly HashSet<string> _called = new(StringComparer.OrdinalIgnoreCase);

    // the host's credentials: Stripe's secret goes to api.stripe.com.
    private const string StripeSecret = "sk_test_51ProviderSecretQ";

    // the host's database, in memory: what a test gives it before its first command. Its connection string holds texts no other has.
    private const string ConnectionString = "Host=db_Secret;Username=user_Secret;Password=pw_Secret7RecognisableZ";
    private FakeDataSource _data = new();
    private readonly RDWebDatabaseTests.CapturedLog _log = new();

    [TestInitialize]
    public void Initialize()
    {
        _server = new FakeHttpHandler((request, cancellationToken) => _answer(request, cancellationToken));
        var databases = new RDWebDatabases(RDWebDataOptionsTests.Options(("site:Provider", "PostgreSQL"), ("site:ConnectionString", ConnectionString),
            ("broken:Provider", "PostgreSQL")), _log, (_, _) => _data);
        _factory = new RDWebLibraryFactory(new RDWebHttpClient(new RDWebHttpOptions
        {
            Credentials = new() { ["Stripe"] = new RDWebHttpCredential { Secret = StripeSecret, Hosts = ["api.stripe.com"] } },
        }, _server, TimeProvider.System), databases, new JsonObject { ["Shop:Name"] = "Duck shop" });
        _provider = _factory.Create(_session, _runtime);
        _session.Symbols.TryGetInstance(default, out _).ReturnsForAnyArgs(call =>
        {
            if (!_instances.TryGetValue(call.ArgAt<VBRuntimeObjectId>(0), out var instance))
            {
                return false;
            }

            call[1] = instance;
            return true;
        });
        _session.Symbols.Resolver.TryGetAddress(default!, out _).ReturnsForAnyArgs(call =>
        {
            var place = call.ArgAt<Symbol>(0) is VBPredeclaredInstanceSymbol { Name: var name } ? _defaultInstances.FindIndex(each => each.Name == name) : -1;
            call[1] = new MemoryAddress(place);
            return place >= 0;
        });
        _session.Symbols.Resolver.TryRead(default(MemoryAddress), out _).ReturnsForAnyArgs(call =>
        {
            call[1] = new VBObjectValue(_defaultInstances[(int)call.ArgAt<MemoryAddress>(0).Value].Held).Handle;
            return true;
        });
    }

    [TestCleanup]
    public void Cleanup() => _factory.Dispose();

    private static IRuntimeValue S(string value) => new VBStringValue(value).RuntimeValue;

    private static IRuntimeValue L(int value) => new VBLongValue(value).RuntimeValue;

    private static IRuntimeValue O(VBRuntimeObjectId value) => new VBObjectValue(value).RuntimeValue;

    // a Variant parameter's argument, as the caller passes it: let-coerced ByVal to a Variant (MS-VBAL §5.3.1.11).
    private static IRuntimeValue V(VBTypedValue value) => new VBVariantValue(value).RuntimeValue;

    // a string literal given to a Variant parameter.
    private static IRuntimeValue Text(string value) => V(new VBStringValue(value));

    // a class's name given to a Variant parameter, which is its default instance: an object of the session, of a class of the program or of a project it
    // references. The default instance of a referenced project's class is not where the program's own are.
    private IRuntimeValue ClassNamed(string name, string? project = null)
    {
        var (identity, value) = ObjectOfClass(name, project);
        if (project is null)
        {
            _defaultInstances.Add((name, identity));
        }

        return value;
    }

    // an object of a class, given to a Variant parameter.
    private (VBRuntimeObjectId Identity, IRuntimeValue Value) ObjectOfClass(string name, string? project = null)
    {
        var root = new Uri("file:///c:/workspace/");
        var declared = new VBClassModuleSymbol(root, root, name);
        var instance = Substitute.For<IObjectInstance>();
        instance.ClassModule.Returns(project is null ? declared : (VBClassModuleSymbol)declared.With(SymbolProperties.Library, project));
        var identity = new VBRuntimeObjectId();
        _instances[identity] = instance;
        return (identity, V(new VBObjectValue(identity)));
    }

    // RD-VBA's call of the member that key names, with the arguments in the order of its parameters (a class member's receiver first).
    private RuntimeSemanticsEvaluationResult Call(string key, params IRuntimeValue[] arguments)
    {
        var request = new ExternalCallRequest(Members[key], arguments, CallSite);
        _called.Add(key);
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
                S(RDWebRequests.RequestOf(request, new Dictionary<string, FrozenSet<string>>()).ToJsonString()))));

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

        Value("RDWeb.ServiceCollection.AddSingleton/method", O(services), Text("IClock"), Text("Services.MakeClock"));
        Value("RDWeb.ServiceCollection.AddTransient/method", O(services), Text("IAudit"), Text("Services.MakeAudit"));
        Value("RDWeb.ServiceCollection.AddScoped/method", O(services), Text("IOrders"), Text("Services.MakeOrders"));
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
        => Assert.AreEqual("""{"services":[],"authentication":[],"policies":[],"filters":[],"exceptionHandler":""}""",
            RecordedBy(Builder()).ToJsonString());

    [TestMethod]
    public void AnExceptionHandler_IsRecorded_AndAnEmptyNameOrASecondOne_IsError5()
    {
        var builder = Builder();
        IsError5("RDWeb.WebApplicationBuilder.UseExceptionHandler/method", O(builder), S(string.Empty));

        Value("RDWeb.WebApplicationBuilder.UseExceptionHandler/method", O(builder), S("Errors.AnswerTo"));
        IsError5("RDWeb.WebApplicationBuilder.UseExceptionHandler/method", O(builder), S("Errors.Other"));

        Assert.AreEqual("Errors.AnswerTo", (string?)RecordedBy(builder)["exceptionHandler"], "the first one stays");
    }

    // AddScoped "IClock", SystemClock: a class's name is its default instance, an object, which stands for its class. Nothing is asked of the object: this
    // runtime fails a test that let-coerces one, which is what reads a default member. A class named in text is recorded as the text it is.
    [TestMethod]
    public void AServiceMadeByAClass_IsRecordedByIt_WithNothingAskedOfItsObject()
    {
        var builder = Builder();
        var services = ObjectOf("RDWeb.WebApplicationBuilder.Services/get", O(builder));

        Value("RDWeb.ServiceCollection.AddScoped/method", O(services), Text("IClock"), ClassNamed("SystemClock"));
        Value("RDWeb.ServiceCollection.AddTransient/method", O(services), Text("IAudit"), ClassNamed("FileAudit"));
        Value("RDWeb.ServiceCollection.AddSingleton/method", O(services), Text("IOrders"), Text("SqlOrders"));
        Value("RDWeb.ServiceCollection.AddScoped/method", O(services), Text("IPrices"), ClassNamed("ListPrices", "Shop"));

        Assert.AreEqual(
            """[{"name":"IClock","lifetime":"Scoped","class":"SystemClock"},"""
            + """{"name":"IAudit","lifetime":"Transient","class":"FileAudit"},"""
            + """{"name":"IOrders","lifetime":"Singleton","factory":"SqlOrders"},"""
            + """{"name":"IPrices","lifetime":"Scoped","class":"Shop.ListPrices"}]""", RecordedBy(builder)["services"]!.ToJsonString());
    }

    // AddScoped IClock, SystemClock: the service's name is a class's default instance, and not text. The host shows the error's description, which names
    // what to write.
    [TestMethod]
    [DataRow("AddTransient")]
    [DataRow("AddScoped")]
    [DataRow("AddSingleton")]
    public void AServiceNamedByAnObject_IsError5_WhoseDescriptionNamesTheTextToWrite_AndIsNotRecorded(string method)
    {
        var builder = Builder();
        var services = O(ObjectOf("RDWeb.WebApplicationBuilder.Services/get", O(builder)));

        var error = ErrorOf($"RDWeb.ServiceCollection.{method}/method", services, ClassNamed("IClock"), Text("SystemClock"));

        Assert.AreEqual(5, error.ErrorId);
        StringAssert.Contains(error.Description, "\"IClock\"");
        Assert.IsEmpty(RecordedBy(builder)["services"]!.AsArray());
    }

    // Set cache = New Cache: cache.Size = 10: services.AddScoped "ICache", cache. A machine that serves makes the service itself, so the object is refused
    // rather than its state lost; the class's own default instance is another object, and is accepted.
    [TestMethod]
    [DataRow("AddTransient")]
    [DataRow("AddScoped")]
    public void AServiceGivenAnObjectThatIsNotItsClassesDefaultInstance_IsError5_AndIsNotRecorded(string method)
    {
        var builder = Builder();
        var services = O(ObjectOf("RDWeb.WebApplicationBuilder.Services/get", O(builder)));
        var named = ClassNamed("Cache");

        IsError5($"RDWeb.ServiceCollection.{method}/method", services, Text("ICache"), ObjectOfClass("Cache").Value);

        Assert.IsEmpty(RecordedBy(builder)["services"]!.AsArray());
        Value($"RDWeb.ServiceCollection.{method}/method", services, Text("ICache"), named);
        Assert.HasCount(1, RecordedBy(builder)["services"]!.AsArray());
    }

    // AddSingleton "IClock", SystemClock and AddSingleton "IClock", New SystemClock: the object is the service, and nothing is asked of it.
    [TestMethod]
    [DataRow(true, DisplayName = "a default instance")]
    [DataRow(false, DisplayName = "New")]
    public void ASingletonGivenAnObject_IsRecordedAsAnInstanceOfItsClass(bool isDefaultInstance)
    {
        var builder = Builder();
        var services = O(ObjectOf("RDWeb.WebApplicationBuilder.Services/get", O(builder)));

        Value("RDWeb.ServiceCollection.AddSingleton/method", services, Text("IClock"),
            isDefaultInstance ? ClassNamed("SystemClock") : ObjectOfClass("SystemClock").Value);

        Assert.AreEqual("""[{"name":"IClock","lifetime":"Singleton","instance":"SystemClock"}]""", RecordedBy(builder)["services"]!.ToJsonString());
    }

    // Nothing is an object of no class: it is let-coerced to a String, as an argument of a String parameter is, and the error is the coercion's own.
    [TestMethod]
    [DataRow(true, DisplayName = "the name")]
    [DataRow(false, DisplayName = "the factory")]
    public void AServiceArgumentThatIsNoClassAndNoText_IsItsCoercionsError(bool isName)
    {
        var services = O(ObjectOf("RDWeb.WebApplicationBuilder.Services/get", O(Builder())));
        _runtime.Coerced = RuntimeSemanticsEvaluationResult.Error(new VBRuntimeErrorInfo(91, CallSite, "Object variable not set", string.Empty));
        var nothing = V(VBObjectValue.Nothing);

        var error = ErrorOf("RDWeb.ServiceCollection.AddScoped/method", services, isName ? nothing : Text("IClock"),
            isName ? Text("Services.MakeClock") : nothing);

        Assert.AreEqual(91, error.ErrorId);
    }

    // a name and a factory are both required, so one alone does not compile; and a Variant takes a text and an object, so that an object is this library's error.
    [TestMethod]
    public void ARegistration_RequiresItsTwoArguments_EachAVariantByValue()
    {
        var members = Description.Classes.Single(declared => declared.Name == "ServiceCollection").Members;

        CollectionAssert.AreEquivalent(new[] { "AddScoped", "AddSingleton", "AddTransient" }, members.Select(member => member.Name).ToArray());
        foreach (var member in members)
        {
            Assert.AreEqual("Name Variant, Factory Variant", string.Join(", ", member.Parameters
                .Where(parameter => parameter is { IsByVal: true, IsOptional: false }).Select(parameter => $"{parameter.Name} {parameter.Type}")), member.Name);
        }
    }

    // what Program.Run is refused, as the host's startup error shows it: each row is the whole description, so an argument it must not quote, such as a
    // claim's value or a factory's text, which can be a setting's value, fails it. "New Cache" stands for an object of the class Cache that is not its
    // default instance, and culture "" for English.
    [TestMethod]
    [DataRow("", "ServiceCollection.AddScoped", new[] { "ICache", "New Cache" },
        "AddScoped \"ICache\" is given an object of the class Cache, and RDWeb makes the service from the class: write \"Cache\", in quotes",
        DisplayName = "an object as factory")]
    [DataRow("", "ServiceCollection.AddSingleton", new[] { "IClock", "" }, "AddSingleton \"IClock\" needs a factory, and the one it is given is empty",
        DisplayName = "no factory")]
    [DataRow("", "ServiceCollection.AddScoped", new[] { "", "factory_Secret" }, "AddScoped needs a name, and the one it is given is empty",
        DisplayName = "a service with no name")]
    [DataRow("", "ServiceCollection.AddTransient", new[] { "", "New Cache" }, "AddTransient needs a name, and the one it is given is empty",
        DisplayName = "no name, and an object as factory")]
    [DataRow("", "AuthorizationBuilder.AddPolicy", new[] { "", "role_Secret", "claim_Secret", "", "" },
        "AddPolicy needs a name, and the one it is given is empty", DisplayName = "a policy with no name")]
    [DataRow("", "AuthorizationBuilder.AddPolicy", new[] { "Admins", "", "", "", "" },
        "The policy \"Admins\" is incomplete: it needs a role, a claim or a scheme; a claim value needs its claim",
        DisplayName = "neither a role, a claim nor a scheme")]
    [DataRow("", "AuthorizationBuilder.AddPolicy", new[] { "Staff", "role_Secret", "", "value_Secret", "scheme_Secret" },
        "The policy \"Staff\" is incomplete: it needs a role, a claim or a scheme; a claim value needs its claim",
        DisplayName = "a claim value without its claim")]
    [DataRow("", "WebApplicationBuilder.UseFilter", new[] { "" }, "UseFilter needs a name, and the one it is given is empty",
        DisplayName = "a filter with no name")]
    [DataRow("", "AuthenticationBuilder.JwtBearer", new[] { "" }, "JwtBearer needs a name, and the one it is given is empty",
        DisplayName = "a JwtBearer scheme with no name")]
    [DataRow("", "AuthenticationBuilder.OpenIdConnect", new[] { "" }, "OpenIdConnect needs a name, and the one it is given is empty",
        DisplayName = "an OpenIdConnect scheme with no name")]
    [DataRow("fr", "ServiceCollection.AddScoped", new[] { "ICache", "New Cache" },
        "AddScoped \"ICache\" reçoit un objet de la classe Cache, et RDWeb crée le service à partir de la classe : écrivez \"Cache\", entre guillemets",
        DisplayName = "fr: an object as factory")]
    [DataRow("fr", "ServiceCollection.AddSingleton", new[] { "IClock", "" }, "AddSingleton \"IClock\" exige une fabrique, et celle qu'il reçoit est vide",
        DisplayName = "fr: no factory")]
    [DataRow("fr", "AuthorizationBuilder.AddPolicy", new[] { "Admins", "", "", "", "" },
        "La stratégie \"Admins\" est incomplète : il lui faut un rôle, une revendication ou un schéma; une valeur de revendication exige sa revendication",
        DisplayName = "fr: an incomplete policy")]
    [DataRow("fr", "WebApplicationBuilder.UseFilter", new[] { "" }, "UseFilter exige un nom, et celui qu'il reçoit est vide", DisplayName = "fr: no name")]
    [DataRow("", "WebApplicationBuilder.UseExceptionHandler", new[] { "" }, "UseExceptionHandler needs a name, and the one it is given is empty",
        DisplayName = "an exception handler with no name")]
    [DataRow("", "WebApplicationBuilder.UseExceptionHandler", new[] { "Errors.Other" },
        "UseExceptionHandler is called a second time, and a program names one exception handler", DisplayName = "a second exception handler")]
    [DataRow("fr", "WebApplicationBuilder.UseExceptionHandler", new[] { "Errors.Other" },
        "UseExceptionHandler est appelée une deuxième fois, et un programme nomme un seul gestionnaire d'erreurs",
        DisplayName = "fr: a second exception handler")]
    public void ARegistrationTheLibraryRefuses_IsError5_WhoseDescriptionSaysWhich(string culture, string member, string[] arguments, string description)
    {
        var builder = O(Builder());
        var (owner, isService) = (member[..member.IndexOf('.')], member.StartsWith("ServiceCollection.", StringComparison.Ordinal));
        var receiver = owner switch
        {
            "ServiceCollection" => O(ObjectOf("RDWeb.WebApplicationBuilder.Services/get", builder)),
            "AuthorizationBuilder" => O(ObjectOf("RDWeb.WebApplicationBuilder.Authorization/get", builder)),
            "AuthenticationBuilder" => O(ObjectOf("RDWeb.WebApplicationBuilder.Authentication/get", builder)),
            _ => builder,
        };
        IRuntimeValue[] given = [.. arguments.Select(argument => !isService ? S(argument)
            : argument == "New Cache" ? ObjectOfClass("Cache").Value
            : Text(argument))];
        // a second exception handler is refused: the first is named here.
        if (member == "WebApplicationBuilder.UseExceptionHandler" && arguments[0].Length > 0)
        {
            Value($"RDWeb.{member}/method", builder, S("Errors.AnswerTo"));
        }

        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        VBRuntimeErrorInfo error;
        try
        {
            error = ErrorOf($"RDWeb.{member}/method", [receiver, .. given]);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }

        Assert.AreEqual(5, error.ErrorId, "error 5, Invalid procedure call or argument");
        Assert.AreEqual(description, error.Description);
        Assert.AreEqual("RDWeb", _runtime.Sources[error.ErrorId], "Err.Source is the library");
    }

    [TestMethod]
    public void TheConfiguration_ReadsAKeyInAnyCase_AndIsEmptyForAKeyItHasNot()
    {
        var configuration = ObjectOf("RDWeb.WebApplicationBuilder.Configuration/get", O(Builder(new JsonObject { ["RDWeb:App:Name"] = "Orders" })));

        Assert.AreEqual("Orders", ((VBStringValue)Value("RDWeb.Configuration.Item/get", O(configuration), S("rdweb:app:name"))).Value);
        Assert.IsInstanceOfType<VBEmptyValue>(Value("RDWeb.Configuration.Item/get", O(configuration), S("RDWeb:App:Port")));
    }

    // what a parameter As RDWeb.Configuration is given: the factory's, whatever the session.
    [TestMethod]
    public void TheHostsConfiguration_IsTheFactorys_OneObjectOfTheSession_AndIsEmptyForAKeyItHasNot()
    {
        var configuration = ObjectOf("RDWeb.Requests.HostConfiguration/method");

        Assert.AreSame(_factory.Configuration, _runtime.HandleOf(configuration));
        Assert.AreEqual(configuration, ObjectOf("RDWeb.Requests.HostConfiguration/method"), "the same object each time (Is)");
        Assert.AreEqual("Duck shop", StringOf("RDWeb.Configuration.Item/get", O(configuration), S("shop:NAME")));
        Assert.IsInstanceOfType<VBEmptyValue>(Value("RDWeb.Configuration.Item/get", O(configuration), S("Shop:Port")));
    }

    [TestMethod]
    public void ACallOfAnotherLibrary_IsNotTheLibrarys()
    {
        var member = (VBTypeMemberSymbol)Members["RDWeb.Results.Ok/method"].With(SymbolProperties.ExternalTarget, "RDTest.Assert.IsTrue/method");
        var request = new ExternalCallRequest(member, [], CallSite);

        Assert.IsFalse(_provider.CanDispatch(request));
    }

    // the error a call raises, at the call.
    private VBRuntimeErrorInfo ErrorOf(string key, params IRuntimeValue[] arguments)
    {
        var result = Call(key, arguments);
        Assert.IsTrue(result.IsError, $"{key} raises an error");
        var error = (VBRuntimeErrorInfo)result.ErrorInfo!;
        Assert.AreEqual(CallSite, error.Location, "at the call");
        return error;
    }

    private VBRuntimeObjectId CreateRequest(string method, string url, string credential = "")
        => ObjectOf("RDWeb.HttpClient.CreateRequest/method", S(method), S(url), S(credential));

    [TestMethod]
    public void ARequest_MadeAndSentThroughTheLibrary_GivesTheServersResponse_ThroughEveryMemberOfItsClasses()
    {
        _answer = (_, _) =>
        {
            var response = FakeHttpHandler.Answer(HttpStatusCode.Created, "{\"id\":\"cs_1\"}", "application/json");
            response.ReasonPhrase = "Created";
            response.Headers.TryAddWithoutValidation("Request-Id", "req_9");
            return response;
        };
        var request = CreateRequest("POST", "https://api.stripe.com/v1/checkout/sessions", "Stripe");
        Value("RDWeb.HttpRequestMessage.SetHeader/method", O(request), S("Idempotency-Key"), S("order-7"));
        Value("RDWeb.HttpRequestMessage.AddFormField/method", O(request), S("mode"), S("subscription"));
        Value("RDWeb.HttpRequestMessage.Timeout/let", O(request), L(3000));
        var text = CreateRequest("PUT", "https://api.example.com/notes/1");
        Value("RDWeb.HttpRequestMessage.SetText/method", O(text), S("hello"));

        var response = ObjectOf("RDWeb.HttpClient.Send/method", O(request));
        ObjectOf("RDWeb.HttpClient.Send/method", O(text));

        Assert.AreEqual(("POST", "https://api.stripe.com/v1/checkout/sessions", 3000), (StringOf("RDWeb.HttpRequestMessage.Method/get", O(request)),
            StringOf("RDWeb.HttpRequestMessage.Url/get", O(request)), LongOf("RDWeb.HttpRequestMessage.Timeout/get", O(request))));
        Assert.AreEqual((201, "Created", true), (LongOf("RDWeb.HttpResponseMessage.StatusCode/get", O(response)),
            StringOf("RDWeb.HttpResponseMessage.ReasonPhrase/get", O(response)), BooleanOf("RDWeb.HttpResponseMessage.IsSuccessStatusCode/get", O(response))));
        Assert.AreEqual("req_9", StringOf("RDWeb.HttpResponseMessage.Header/method", O(response), S("request-id")));
        CollectionAssert.IsSubsetOf(new[] { "Request-Id: req_9", "Content-Type: application/json" },
            StringOf("RDWeb.HttpResponseMessage.AllHeaders/get", O(response)).Split("\r\n"));
        Assert.AreEqual("application/json", StringOf("RDWeb.HttpResponseMessage.ContentType/get", O(response)));
        Assert.AreEqual("{\"id\":\"cs_1\"}", StringOf("RDWeb.HttpResponseMessage.Text/get", O(response)));
        Assert.AreEqual("caf%C3%A9%20au%20lait", StringOf("RDWeb.HttpClient.UrlEncode/method", S("café au lait")));

        var (stripe, notes) = (_server.Requests[0], _server.Requests[1]);
        Assert.AreEqual(("Bearer " + StripeSecret, "order-7", "mode=subscription"), (stripe.Headers["Authorization"], stripe.Headers["Idempotency-Key"], stripe.Body));
        Assert.AreEqual(("hello", "text/plain; charset=utf-8"), (notes.Body, notes.Headers["Content-Type"]), "SetText's content type, when it is left out");
        var members = Members.Keys.Where(key => key.StartsWith("RDWeb.HttpClient.", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("RDWeb.HttpRequestMessage.", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("RDWeb.HttpResponseMessage.", StringComparison.OrdinalIgnoreCase));
        CollectionAssert.AreEquivalent(members.ToList(), _called.ToList(), "every member of the module and its classes is answered");
    }

    [TestMethod]
    [DataRow("GET", "/relative", "", 5, DisplayName = "a URL that is not absolute: 5")]
    [DataRow("GE T", "https://api.stripe.com/", "", 5, DisplayName = "a method that is not a token: 5")]
    [DataRow("GET", "https://api.stripe.com/", "Paypal", 5, DisplayName = "a credential the host has not: 5")]
    [DataRow("GET", "https://evil.example.com/", "Stripe", 70, DisplayName = "a credential for a host it does not list: 70")]
    public void ARequestThatCannotBeMade_IsItsError(string method, string url, string credential, int number)
    {
        var error = ErrorOf("RDWeb.HttpClient.CreateRequest/method", S(method), S(url), S(credential));

        Assert.AreEqual(number, error.ErrorId);
        Assert.DoesNotContain(StripeSecret, error.Verbose ?? string.Empty);
    }

    [TestMethod]
    public void AHeaderTheClientOwns_ABodyOfTheOtherKind_AndANegativeTimeout_AreError5()
    {
        var request = CreateRequest("POST", "https://api.stripe.com/v1/customers", "Stripe");
        Value("RDWeb.HttpRequestMessage.AddFormField/method", O(request), S("email"), S("a@example.com"));

        IsError5("RDWeb.HttpRequestMessage.SetHeader/method", O(request), S("Authorization"), S("Bearer mine"));
        IsError5("RDWeb.HttpRequestMessage.SetText/method", O(request), S("{}"), S("application/json"));
        IsError5("RDWeb.HttpRequestMessage.Timeout/let", O(request), L(-1));
        IsError5("RDWeb.HttpClient.Send/method", O(ObjectOf("RDWeb.Results.Ok/method")));
    }

    [TestMethod]
    public void AFailedExchange_IsItsHttpErrorsNumber_AtTheCall_AndNoBreak()
    {
        _answer = (_, _) => throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known.");

        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.InvariantCulture;
        VBRuntimeErrorInfo error;
        try
        {
            error = ErrorOf("RDWeb.HttpClient.Send/method", O(CreateRequest("GET", "https://api.stripe.com/v1/balance", "Stripe")));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = culture;
        }

        Assert.AreEqual(unchecked((int)0x80072EE7), error.ErrorId, "httpNameNotResolved");
        Assert.AreEqual("The server name or address could not be resolved", error.Description, "its own description, in the user interface's language");
        Assert.AreEqual("RDWeb", _runtime.Sources[error.ErrorId], "Err.Source is the library");
        StringAssert.Contains(error.Verbose, "GET https://api.stripe.com/v1/balance");
        _session.Halt.DidNotReceiveWithAnyArgs().Request(default);
    }

    // RD-VBA's call of HttpClient.Send, with the run's token the runtime gives it.
    private Task<RuntimeSemanticsEvaluationResult> SendAsync(VBRuntimeObjectId request, CancellationToken run)
    {
        var call = new ExternalCallRequest(Members["RDWeb.HttpClient.Send/method"], [O(request)], CallSite) { Cancellation = run };
        return Task.Run(() => _provider.Dispatch(call, Substitute.For<IRuntimeSymbolResolver>()), TestContext.CancellationToken);
    }

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task TheRunsCancellation_EndsASend_AsABreakAtTheCall_AndOnceTheBreakIsAcknowledgedTheNextSendIsAnswered()
    {
        using var reached = new ManualResetEventSlim();
        _answer = (request, cancellationToken) =>
        {
            if (request.RequestUri!.AbsolutePath == "/slow")
            {
                reached.Set();
                cancellationToken.WaitHandle.WaitOne();
                throw new TaskCanceledException("the request was cancelled", null, cancellationToken);
            }

            return FakeHttpHandler.Answer(HttpStatusCode.OK, "fast");
        };
        using var run = new CancellationTokenSource();

        var sending = SendAsync(CreateRequest("GET", "https://api.example.com/slow"), run.Token);
        reached.Wait(TestContext.CancellationToken);
        await run.CancelAsync();
        var cancelled = await sending;
        var next = await SendAsync(CreateRequest("GET", "https://api.example.com/fast"), CancellationToken.None);

        Assert.IsTrue(cancelled.IsError, "a cancelled call has no answer");
        Assert.AreEqual(18, cancelled.ErrorInfo!.ErrorId, "User interrupt");
        _session.Halt.Received(1).Request(RuntimeHaltKind.Break, CallSite);
        Assert.IsTrue(next.IsSuccess, "with the break acknowledged, the runtime gives no token, and the next call is answered");
    }

    [TestMethod]
    public void HttpClientSendAndDatabaseExecute_AreInTheNetworkCategory_AndEveryOtherMemberInTheWorkspace()
    {
        string[] network = ["RDWeb.HttpClient.Send/method", "RDWeb.Database.Execute/method"];
        CollectionAssert.IsSubsetOf(network, Members.Keys.ToList());

        foreach (var (key, member) in Members)
        {
            var category = _provider.CategoryOf(new ExternalCallRequest(member, [], CallSite));

            Assert.AreEqual(network.Contains(key, StringComparer.OrdinalIgnoreCase)
                ? RDCore.SDK.Runtime.ExecutionCategory.Network
                : RDCore.SDK.Runtime.ExecutionCategory.Workspace, category, key);
        }
    }

    // RDWeb's enumeration HttpError, as the library describes it to RD-VBA, is the client's: each member's name and number, and a description in English
    // and in French.
    [TestMethod]
    public void TheHttpErrorEnumeration_IsTheClients_WithADescriptionInEachLanguage()
    {
        var described = Description.Enums.Single(declared => declared.Name == "HttpError").Members.ToDictionary(member => member.Name, member => member.Value);
        var errors = Enum.GetValues<HttpError>().ToDictionary(error => error.ToString(), error => (long)(int)error);
        var resources = new System.Resources.ResourceManager("RDCore.Web.Runtime.Http.RDWebHttpResources", typeof(RDWebLibrary).Assembly);

        CollectionAssert.AreEquivalent(errors.ToList(), described.ToList());
        foreach (var error in errors.Keys)
        {
            var english = resources.GetString($"HttpError_{error}", System.Globalization.CultureInfo.InvariantCulture);
            var french = resources.GetString($"HttpError_{error}", new System.Globalization.CultureInfo("fr-CA"));
            Assert.IsFalse(string.IsNullOrEmpty(english), $"{error} has an English description");
            Assert.AreNotEqual(english, french, $"{error} has a French description");
        }
    }

    private static PostgresException Server(string state, string message = "refused") => new(message, "ERROR", "ERROR", state);

    private VBRuntimeObjectId Database(string name = "site") => ObjectOf("RDWeb.Databases.Item/method", S(name));

    private RuntimeSemanticsEvaluationResult Execute(VBRuntimeObjectId database, CancellationToken run = default)
    {
        var call = new ExternalCallRequest(Members["RDWeb.Database.Execute/method"], [O(database), S("SELECT 1")], CallSite) { Cancellation = run };
        return _provider.Dispatch(call, Substitute.For<IRuntimeSymbolResolver>());
    }

    [TestMethod]
    public void ACommand_RunAndReadThroughTheLibrary_GivesItsRows_ThroughEveryMemberOfTheDatabaseClasses()
    {
        _data = new FakeDataSource(new FakeResult(("version", "text", typeof(string)), ("notes", "text", typeof(string)))
            .With("1.0", DBNull.Value)
            .With("2.0", "fixes"))
        {
            RecordsAffected = 3,
        };
        var database = Database("SITE");

        var provider = StringOf("RDWeb.Database.Provider/get", O(database));
        var rows = ObjectOf("RDWeb.Database.Execute/method", O(database), S("SELECT version, notes FROM release"));
        var (first, second) = (ObjectOf("RDWeb.Rows.Item/method", O(rows), L(1)), ObjectOf("RDWeb.Rows.Item/method", O(rows), L(2)));

        Assert.AreEqual(("PostgreSQL", 2, 3), (provider, LongOf("RDWeb.Rows.Count/get", O(rows)), LongOf("RDWeb.Rows.Affected/get", O(rows))));
        Assert.AreEqual("SELECT version, notes FROM release", _data.CommandText);
        Assert.AreEqual(("\"1.0\"", "<null>", "\"2.0\"", "\"fixes\""), (StringOf("RDWeb.Row.Item/method", O(first), S("Version")),
            StringOf("RDWeb.Row.Item/method", O(first), S("notes")), StringOf("RDWeb.Row.Item/method", O(second), S("version")),
            StringOf("RDWeb.Row.Item/method", O(second), S("NOTES"))));
        var members = Members.Keys.Where(key => key.StartsWith("RDWeb.Databases.", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("RDWeb.Database.", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("RDWeb.Rows.", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("RDWeb.Row.", StringComparison.OrdinalIgnoreCase));
        CollectionAssert.AreEquivalent(members.ToList(), _called.ToList(), "every member of the module and its classes is answered");
    }

    [TestMethod]
    [DataRow("nowhere", "nowhere", DisplayName = "a database the host has not")]
    [DataRow("broken", "RDWeb:Data:broken:ConnectionString", DisplayName = "a database with a wrong key")]
    public void ADatabaseThatCannotBeGiven_IsError5_SayingWhich(string name, string said)
    {
        var error = ErrorOf("RDWeb.Databases.Item/method", S(name));

        Assert.AreEqual(5, error.ErrorId);
        Assert.Contains(said, error.Verbose);
    }

    [TestMethod]
    public void ARowOutOfRange_IsError9_AndAColumnTheRowsDoNotHave_IsError5()
    {
        _data = new FakeDataSource(new FakeResult(("n", "integer", typeof(int))).With(1));
        var rows = ObjectOf("RDWeb.Database.Execute/method", O(Database()), S("SELECT 1 AS n"));
        var row = ObjectOf("RDWeb.Rows.Item/method", O(rows), L(1));

        Assert.AreEqual(9, ErrorOf("RDWeb.Rows.Item/method", O(rows), L(0)).ErrorId, "rows count from 1");
        Assert.AreEqual(9, ErrorOf("RDWeb.Rows.Item/method", O(rows), L(2)).ErrorId, "past the last row");
        IsError5("RDWeb.Row.Item/method", O(row), S("absent"));
    }

    // an object of the program's, which the platform reads as that JSON, or fails to read with that error.
    private IRuntimeValue Given(JsonNode? json, IVBRaisableError? error = null)
    {
        var identity = new VBRuntimeObjectId();
        _runtime.Given[identity] = (json, error);
        return O(identity);
    }

    [TestMethod]
    public void TheParameters_GiveEachNameOfTheSqlItsValue()
    {
        _data = new FakeDataSource { RecordsAffected = 1 };
        var parameters = Given(new JsonObject { ["Id"] = 7, ["Notes"] = "fixed", ["OwnerId"] = 9 });

        var rows = ObjectOf("RDWeb.Database.Execute/method", O(Database()), S("UPDATE release SET notes = @Notes WHERE id = @id"), parameters);

        Assert.AreEqual(1, LongOf("RDWeb.Rows.Affected/get", O(rows)));
        Assert.AreEqual("UPDATE release SET notes =  $1 WHERE id =  $2", _data.CommandText);
        CollectionAssert.AreEqual(new object[] { "fixed", 7 }, _data.Parameters.Select(parameter => parameter.Value).ToArray());
    }

    [TestMethod]
    public void ParametersLeftOut_OrNothing_AreNoValues_SoTheSqlRunsOnlyWhenItUsesNoName()
    {
        var database = O(Database());
        foreach (var leftOut in new IRuntimeValue[][] { [], [VBObjectValue.Nothing.RuntimeValue] })
        {
            _data.CommandText = null;

            var refused = ErrorOf("RDWeb.Database.Execute/method", [database, S("DELETE FROM release WHERE id = @id"), .. leftOut]);
            Assert.AreEqual((449, (string?)null), (refused.ErrorId, _data.CommandText));

            ObjectOf("RDWeb.Database.Execute/method", [database, S("SELECT 1"), .. leftOut]);
            Assert.AreEqual("SELECT 1", _data.CommandText);
        }
    }

    // RDJson's refusal of a value, or what a Property Get of the program's raised, wherever it raised it.
    [TestMethod]
    public void TheErrorOfReadingTheParameters_IsTheCallsError_Unchanged_AndNothingConnects()
    {
        var elsewhere = new SourceLocation(new Uri("file:///c:/workspace/Release.cls"), new SourceRange(3, 4, 3, 20));
        IVBRaisableError raised = new VBRuntimeErrorInfo(1234, elsewhere, "the property's own", "its verbose");

        var result = Call("RDWeb.Database.Execute/method", O(Database()), S("SELECT @Id"), Given(null, raised));

        Assert.AreSame(raised, result.ErrorInfo);
        Assert.AreEqual(0, _data.Opened);
    }

    [TestMethod]
    [DataRow("DELETE FROM release WHERE id = @id", "ids", 449, "'@id'", DisplayName = "a name with no value: 449")]
    [DataRow("SELECT version FROM release WHERE id <@id", "id", 5, "the SQL", DisplayName = "a text that isn't read for certain: 5")]
    public void ACallThatIsNotSent_IsItsError_SayingWhatIsWrong_WithoutAValue(string sql, string key, int number, string said)
    {
        var error = ErrorOf("RDWeb.Database.Execute/method", O(Database()), S(sql), Given(new JsonObject { [key] = "value_Secret" }));

        Assert.AreEqual((number, 0), (error.ErrorId, _data.Opened));
        StringAssert.StartsWith(error.Verbose, "site: ");
        Assert.Contains(said, error.Verbose);
        Assert.DoesNotContain("_Secret", $"{error.Description} {error.Verbose}");
        Assert.IsEmpty(_log.Lines);
    }

    [TestMethod]
    [DataRow("23505", DataError.dataUniqueViolation, "A row with this key already exists.", DisplayName = "a refused command")]
    [DataRow(null, DataError.dataUnavailable, "The database can't be reached.", DisplayName = "a database that cannot be opened")]
    public void AFailedCommand_IsItsDataErrorsNumber_AtTheCall_AndNoBreak(string? state, object number, string description)
    {
        if (state is null)
        {
            _data.Opening = _ => Task.FromException(new InvalidOperationException("no route"));
        }
        else
        {
            _data.Running = _ => Task.FromException(Server(state));
        }

        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.InvariantCulture;
        VBRuntimeErrorInfo error;
        try
        {
            error = ErrorOf("RDWeb.Database.Execute/method", O(Database()), S("SELECT 1"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = culture;
        }

        Assert.AreEqual((int)(DataError)number, error.ErrorId);
        Assert.AreEqual(description, error.Description);
        Assert.AreEqual("RDWeb", _runtime.Sources[error.ErrorId], "Err.Source is the library");
        StringAssert.StartsWith(error.Verbose, "site: ");
        _session.Halt.DidNotReceiveWithAnyArgs().Request(default);
    }

    [TestMethod]
    [DataRow("interval", typeof(TimeSpan), false, 13, DisplayName = "a column of a type that isn't read: 13")]
    [DataRow("integer", typeof(int), true, 6, DisplayName = "a value out of range: 6")]
    public void AColumnOrAValueThatIsNotRead_IsItsError_NamingTheColumn(string typeName, Type type, bool overflows, int number)
    {
        _data = new FakeDataSource(new FakeResult(("late_by", typeName, type))
        {
            Thrown = (_, _) => overflows ? new OverflowException() : null,
        }.With(1));

        var error = ErrorOf("RDWeb.Database.Execute/method", O(Database()), S("SELECT late_by FROM t"));

        Assert.AreEqual(number, error.ErrorId);
        Assert.Contains("late_by", error.Verbose);
    }

    [TestMethod]
    public async Task TheRunsCancellation_EndsACommand_AsABreakAtTheCall_AndOnceTheBreakIsAcknowledgedTheNextCommandIsAnswered()
    {
        _data = new FakeDataSource(new FakeResult(("n", "integer", typeof(int))).With(1));
        _data.Running = _data.WaitAsync;
        var database = Database();
        using var run = new CancellationTokenSource();

        var executing = Task.Run(() => Execute(database, run.Token), TestContext.CancellationToken);
        await Task.WhenAny(_data.Waiting.Task, executing);
        Assert.IsTrue(_data.Waiting.Task.IsCompleted, "the command is running");
        await run.CancelAsync();
        var cancelled = await executing;
        _data.Running = _ => Task.CompletedTask;
        var next = Execute(database);

        Assert.IsTrue(cancelled.IsError, "a cancelled call has no rows");
        Assert.AreEqual(18, cancelled.ErrorInfo!.ErrorId, "User interrupt");
        _session.Halt.Received(1).Request(RuntimeHaltKind.Break, CallSite);
        Assert.IsTrue(next.IsSuccess, next.ErrorInfo?.Description);
    }

    // the whole way to a visitor: the error the library raises for a command a server fails, as the run of an unhandled error gives it to the host (its number
    // and description, and its verbose text apart), answered by the host's application.
    [TestMethod]
    [DataRow("Development", "text/html", false)]
    [DataRow("Development", "*/*", false)]
    [DataRow("Staging", "text/html", false)]
    [DataRow("Production", "application/problem+json", false)]
    [DataRow("Development", "text/html", true)]
    [DataRow("Production", "*/*", true)]
    public async Task AFailedCommandTheProgramDoesNotHandle_NeverGivesAVisitorTheServersMessage(string environment, string accept, bool opening)
    {
        const string said = "server_Secret: user_Secret gave the value_Secret";
        if (opening)
        {
            _data.Opening = _ => Task.FromException(new InvalidOperationException(said));
        }
        else
        {
            _data.Running = _ => Task.FromException(
                new PostgresException(said, "ERROR", "ERROR", "22P02", detail: "detail_Secret", constraintName: "constraint_Secret"));
        }

        var failed = ErrorOf("RDWeb.Database.Execute/method", O(Database()), S("SELECT sql_Secret(@Id)"),
            Given(new JsonObject { ["Id"] = "value_Secret" }));
        if (!opening)
        {
            Assert.Contains("constraint_Secret", failed.Verbose, "the error's verbose text, which the editor shows, says more than a visitor gets");
        }

        foreach (var text in _log.Lines.Select(line => line.Text).Append(failed.Description).Append(failed.Verbose))
        {
            Assert.DoesNotContain("pw_Secret", text);
            Assert.DoesNotContain("db_Secret", text);
            Assert.DoesNotContain("value_Secret", text);
        }

        var program = new ScriptedProgram(
            () => new ScriptedMachine(_ => ProgramInvocationResult.RuntimeError(failed.ErrorId, failed.Description, "VBR00000")
                with { ErrorVerbose = failed.Verbose }),
            [ControllerDocument.Of(new Uri("file:///c:/app/Releases.bas"), "api", null,
                new ControllerDocument.Action("Latest", RDWebAnnotations.HttpGet, "releases"))]);
        await using var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args = ["--RDWeb:Composition", "app.rdcomposition"], ContentRootPath = AppContext.BaseDirectory, EnvironmentName = environment,
            },
            (_, _, _) => Task.FromResult<IComposedProgram>(program), TestContext.CancellationToken, new InMemoryFileProvider(),
            builder => builder.WebHost.UseTestServer());
        await host.Application.StartAsync(TestContext.CancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/releases");
        request.Headers.TryAddWithoutValidation("Accept", accept);

        using var response = await host.Application.GetTestClient().SendAsync(request, TestContext.CancellationToken);

        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.AreEqual(environment == "Development" ? failed.Description : null, (string?)JsonNode.Parse(body)!["detail"],
            "the program's error reaches the response in Development only");
        Assert.DoesNotContain("_Secret", $"{response.Headers}{response.Content.Headers}{body}");
    }

    // RDWeb's enumeration DataError, as the library describes it to RD-VBA, is the engine's: each member's name and number, and a description in English and
    // in French.
    [TestMethod]
    public void TheDataErrorEnumeration_IsTheEngines_WithADescriptionInEachLanguage()
    {
        var described = Description.Enums.Single(declared => declared.Name == "DataError").Members.ToDictionary(member => member.Name, member => member.Value);
        var errors = Enum.GetValues<DataError>().ToDictionary(error => error.ToString(), error => (long)(int)error);
        var resources = new System.Resources.ResourceManager("RDCore.Web.Runtime.Data.RDWebDataResources", typeof(RDWebLibrary).Assembly);

        CollectionAssert.AreEquivalent(errors.ToList(), described.ToList());
        foreach (var error in errors.Keys)
        {
            var english = resources.GetString($"DataError_{error}", System.Globalization.CultureInfo.InvariantCulture);
            var french = resources.GetString($"DataError_{error}", new System.Globalization.CultureInfo("fr-CA"));
            Assert.IsFalse(string.IsNullOrEmpty(english), $"{error} has an English description");
            Assert.AreNotEqual(english, french, $"{error} has a French description");
        }
    }

    // the platform matches a named argument, and one left out, to the parameters as they are declared here.
    [TestMethod]
    public void TheParameters_AreAnOptionalObjectByValue_AfterTheSql_AndNeedNotBeConstant()
    {
        var parameters = MemberParameters.WithoutMe(MemberParameters.Of(Members["RDWeb.Database.Execute/method"]));

        CollectionAssert.AreEqual(new[] { "Sql", "Parameters" }, parameters.Select(parameter => parameter.Name).ToArray());
        Assert.AreEqual((false, true), (parameters[0].IsOptional, parameters[1].IsOptional));
        Assert.AreEqual(VBObjectType.TypeInfo, parameters[1].ResolvedType);
        Assert.AreEqual(RDCore.SDK.Model.ParameterKind.ExplicitByVal, parameters[1].ParameterKind);
        Assert.IsFalse(parameters[1].GetProperty(SymbolProperties.ConstantOnly));
    }

    // the SQL is meant to be constant text, which the diagnostics read from the symbol; and rows and a row are read by found(i) and found(i)("name").
    [TestMethod]
    public void TheSqlIsAConstantOnlyParameter_AndRowsAndRowHaveADefaultMember()
    {
        var sql = MemberParameters.Of(Members["RDWeb.Database.Execute/method"]).Single(parameter => parameter.Name == "Sql");

        Assert.AreEqual(true, sql.GetProperty(SymbolProperties.ConstantOnly));
        foreach (var key in new[] { "RDWeb.Rows.Item/method", "RDWeb.Row.Item/method" })
        {
            Assert.IsTrue(Members[key].TryGetProperty(SymbolProperties.UserMemId, out var id) && id == 0, $"{key} is the default member");
        }
    }
}
