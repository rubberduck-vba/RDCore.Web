using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using RDCore.Runtime.Hosting;
using RDCore.SDK.Runtime;
using RDCore.SDK.Runtime.Abstract.Execution;
using RDCore.SDK.Runtime.Hosting;
using RDCore.Web.Host;
using RDCore.Web.Tests.Hosting;
using RDCore.Web.Tests.Runtime.Data;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// The <c>Databases</c> module in a program RDCore runs, on a real PostgreSQL server: the composition <c>rdc compose</c> wrote from
/// <c>Samples/RDWebData</c>, served by the host. The examples of the documentation's page, each value RD-VBA sends and reads, the calls that are not sent,
/// the execution policy, the run's end, and what a visitor is told of an error. An integration test, in the Slow and Database categories, which needs what
/// <see cref="RDWebDatabaseIntegrationTests"/> does, on a machine whose time zone is not UTC (on Linux, the <c>TZ</c> environment variable).
/// </summary>
[TestClass]
[TestCategory("Slow")]
[TestCategory("Database")]
public sealed partial class RDWebDatabaseEndToEndTests
{
    private const string Issuer = "https://issuer.test/tenant/v2.0";
    private const string Audience = "api://site";

    private const string Tables = """
        CREATE TYPE mood AS ENUM ('sad', 'glad');
        CREATE TABLE release (
            id serial PRIMARY KEY, version text NOT NULL UNIQUE, published_on timestamp, downloads integer NOT NULL DEFAULT 0, notes text,
            is_public boolean NOT NULL DEFAULT true);
        CREATE TABLE note (id serial PRIMARY KEY, owner_id text NOT NULL, title text, body text);
        CREATE TABLE moment (tz timestamptz, ts timestamp, d date, t time);
        CREATE TABLE document (data jsonb);
        CREATE TABLE reached (how text);
        CREATE TABLE item (id integer PRIMARY KEY);
        INSERT INTO item VALUES (1), (2), (3);
        """;

    // each column of the view each_column: its expression, and the type and the value RD-VBA reads.
    private static readonly (string Name, string Expression, string Type, string Value)[] Columns =
    [
        ("c_boolean", "true", "Boolean", "true"),
        ("c_smallint", "(-5)::smallint", "Integer", "-5"),
        ("c_integer", "5", "Long", "5"),
        ("c_bigint", "5::bigint", "LongLong", "5"),
        ("c_real", "1.5::real", "Single", "1.5"),
        ("c_double", "0.1::double precision", "Double", "0.1"),
        ("c_numeric", "1234567890123456789012345.678", "Decimal", "1234567890123456789012345.678"),
        ("c_money", "12.34::numeric::money", "Decimal", "12.34"),
        ("c_text", "'duck'::text", "String", "\"duck\""),
        ("c_varchar", "'duck'::varchar(4)", "String", "\"duck\""),
        ("c_char", "'ab'::char(3)", "String", "\"ab \""),
        ("c_uuid", "'0F8FAD5B-D9CB-469F-A165-70867728950E'::uuid", "String", "\"0f8fad5b-d9cb-469f-a165-70867728950e\""),
        ("c_name", "'item'::name", "String", "\"item\""),
        ("c_xml", "'<a>1</a>'::xml", "String", "\"<a>1</a>\""),
        ("c_enum", "'sad'::mood", "String", "\"sad\""),
        ("c_bytea", @"'\x01ff'::bytea", "Byte()", "[1, 255]"),
        ("c_date", "'2026-12-23'::date", "Date", "\"2026-12-23T00:00:00\""),
        ("c_endless_date", "'infinity'::date", "Date", "\"9999-12-31T00:00:00\""),
        ("c_time", "'10:20:30'::time", "Date", "\"1899-12-30T10:20:30\""),
        ("c_timestamp", "'2026-12-23 10:20:30'::timestamp", "Date", "\"2026-12-23T10:20:30\""),
        ("c_timestamptz", "'2026-12-23 10:20:30-05'::timestamptz", "Date", "\"2026-12-23T15:20:30\""),
        ("c_first_date", "'0100-01-01'::timestamp", "Date", "\"0100-01-01T00:00:00\""),
        ("c_null", "NULL::integer", "Null", "null"),
        ("j_null", "'null'::jsonb", "Null", "null"),
        ("j_integer", "'5'::jsonb", "Integer", "5"),
        ("j_long", "'40000'::json", "Long", "40000"),
        ("j_past_long", "'3000000000'::jsonb", "Double", "3000000000"),
        ("j_past_double", "'9007199254740993'::jsonb", "Double", "9007199254740992"),
        ("j_fraction", "'0.5'::json", "Double", "0.5"),
        ("j_text", "'\"duck\"'::jsonb", "String", "\"duck\""),
        ("j_true", "'true'::jsonb", "Boolean", "true"),
        ("j_array", "'[1, \"a\", null]'::jsonb", "Variant()", "[1, \"a\", null]"),
        ("j_object", "'{\"a\": 1, \"A\": {\"b\": [2]}}'::jsonb", "Dictionary", "{\"a\": 1, \"A\": {\"b\": [2]}}"),
        ("j_digits", "'{\"n\": 9007199254740993}'::jsonb ->> 'n'", "String", "\"9007199254740993\""),
    ];

    // dates and timestamps that no Date holds: of a year before 100, and -infinity. They are columns of the same view, read one at a time.
    private static readonly (string Name, string Expression)[] TooEarly =
    [
        ("e_year_99", "'0099-12-31 23:59:59'::timestamp"),
        ("e_year_99_tz", "'0099-12-31 23:59:59+00'::timestamptz"),
        ("e_endless", "'-infinity'::timestamp"),
        ("e_endless_tz", "'-infinity'::timestamptz"),
        ("e_year_99_date", "'0099-12-31'::date"),
        ("e_endless_date", "'-infinity'::date"),
    ];

    // a number of a json column that no Double holds.
    private const string TooLarge = "j_too_large";

    // Fixtures/Compose-Fixtures.ps1 rewrites it from the project's source.
    private static readonly string Composition = Path.Combine(AppContext.BaseDirectory, "Fixtures", "RDWebData.rdcomposition");

    private static PostgreSqlSchema _schema = null!;
    private static RsaSecurityKey _key = null!;

    public TestContext TestContext { get; set; } = null!;

    [ClassInitialize]
    public static async Task CreateSchema(TestContext context)
    {
        _key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "site" };
        var columns = string.Join(", ", Columns.Select(column => (column.Name, column.Expression)).Concat(TooEarly)
            .Select(column => $"{column.Expression} AS {column.Name}"));
        _schema = await PostgreSqlSchema.CreateAsync($"{Tables} CREATE VIEW each_column AS SELECT {columns}, '1e400'::json AS {TooLarge}",
            context.CancellationToken);
    }

    [ClassCleanup]
    public static async Task DropSchema()
    {
        if (_schema is not null)
        {
            await _schema.DisposeAsync();
        }
    }

    [GeneratedRegex("\"ExecutionEngine\":[0-9]+")]
    private static partial Regex ComposedEngine();

    // the composition as it is, its code run by the engine given: a composition says which one its machines have, and a host has no option for it.
    private static async Task<IComposedProgram> LoadAsync(string path, ComposedProgramOptions options, VBExecutionEngine engine, CancellationToken token)
    {
        var composed = await File.ReadAllTextAsync(path, token);
        Assert.AreEqual(1, ComposedEngine().Count(composed), "the composition says once which engine runs its code");
        var copy = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.rdcomposition");
        try
        {
            await File.WriteAllTextAsync(copy, ComposedEngine().Replace(composed, $"\"ExecutionEngine\":{(int)engine}"), token);
            return await ComposedProgramFile.LoadAsync(
                copy, options with { LibrariesFolder = Path.Combine(Path.GetDirectoryName(path)!, "Symbols") }, token);
        }
        finally
        {
            File.Delete(copy);
        }
    }

    // the library's connection string, whose session would not be in UTC if the string had its way.
    private static string InAnotherZone(Action<NpgsqlConnectionStringBuilder>? change = null)
        => _schema.ConnectionString(settings =>
        {
            settings.Options = "-c TimeZone=Asia/Tokyo";
            change?.Invoke(settings);
        });

    // the host serving the composition, its database at the connection string, and its machines under a policy whose Network rule is the mode given. In
    // Development, unless a test says otherwise: only there does a 500 say what happened.
    private async Task<(RDWebHostApplication Host, RunningApplication App)> ServeAsync(string? connectionString = null,
        VBExecutionEngine engine = VBExecutionEngine.Compiled, ExecutionPolicyMode network = ExecutionPolicyMode.Allow, string environment = "Development",
        params string[] args)
    {
        var policy = new ExecutionPolicy { Network = new ExecutionRule(network) };
        var host = await RDWebHostApplication.CreateAsync(
            new WebApplicationOptions
            {
                Args =
                [
                    "--RDWeb:Composition", Composition,
                    "--RDWeb:Data:site:Provider", "PostgreSQL", "--RDWeb:Data:site:ConnectionString", connectionString ?? InAnotherZone(),
                    "--RDWeb:Authentication:Site:Kind", "JwtBearer", "--RDWeb:Authentication:Site:Authority", Issuer,
                    "--RDWeb:Authentication:Site:Audiences", Audience, "--RDWeb:Authentication:Site:Claims", "oid",
                    .. args,
                ],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = environment,
            },
            (path, options, token) => LoadAsync(path, options with { Policy = policy }, engine, token),
            TestContext.CancellationToken, new InMemoryFileProvider(), builder =>
            {
                builder.Logging.ClearProviders();
                builder.Services.PostConfigureAll<JwtBearerOptions>(options =>
                {
                    // the class's own key, in place of the issuer's metadata: nothing is fetched.
                    var configuration = new OpenIdConnectConfiguration { Issuer = options.Authority };
                    configuration.SigningKeys.Add(_key);
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                });
            });
        host.Application.Urls.Add("http://127.0.0.1:0");
        return (host, await RunningApplication.StartAsync(host.Application, _ => { }, TestContext.CancellationToken));
    }

    private async Task<(HttpStatusCode Status, string Body, Uri? Location)> SendAsync(RunningApplication app, HttpMethod method, string path,
        string? json = null, string? token = null)
    {
        using var message = new HttpRequestMessage(method, $"api/{path}");
        if (json is not null)
        {
            message.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        if (token is not null)
        {
            message.Headers.Authorization = new("Bearer", token);
        }

        using var response = await app.Client.SendAsync(message, TestContext.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken), response.Headers.Location);
    }

    private async Task<string> GetAsync(RunningApplication app, string path)
    {
        var (status, body, _) = await SendAsync(app, HttpMethod.Get, path);
        Assert.AreEqual(HttpStatusCode.OK, status, $"{path}: {body}");
        return body;
    }

    private Task<string?> ScalarAsync(string sql) => _schema.ScalarAsync(sql, TestContext.CancellationToken);

    private static int? ErrorNumberOf(string body) => (int?)JsonNode.Parse(body)!["errorNumber"];

    private static string TokenOf(params (string Type, string Value)[] claims)
        => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Expires = DateTime.UtcNow.AddHours(1),
            Claims = claims.ToDictionary(claim => claim.Type, claim => (object)claim.Value),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        });

    [TestMethod]
    public async Task AController_AddsFindsRenamesAndListsRows_AndAnswersTheErrorsItHandles()
    {
        await _schema.ExecuteAsync("TRUNCATE release RESTART IDENTITY", TestContext.CancellationToken);
        var (host, app) = await ServeAsync();
        await using var _ = host;
        await using var __ = app;
        const string Release = """{ "Version": "1.0", "PublishedOn": "2026-12-23T10:20:30", "Notes": "l'été", "Downloads": 99 }""";

        var added = await SendAsync(app, HttpMethod.Post, "releases", Release);
        var again = await SendAsync(app, HttpMethod.Post, "releases", Release);

        Assert.AreEqual(HttpStatusCode.Created, added.Status, added.Body);
        Assert.AreEqual("/api/releases/1", added.Location?.OriginalString);
        Assert.AreEqual(HttpStatusCode.Conflict, again.Status, again.Body);
        Assert.AreEqual("0 l'été", await ScalarAsync("SELECT downloads || ' ' || notes FROM release"), "a member the SQL does not name writes nothing");
        Assert.AreEqual("\"2026-12-23T10:20:30\"", await GetAsync(app, "releases/1.0"));
        Assert.AreEqual(HttpStatusCode.NotFound, (await SendAsync(app, HttpMethod.Get, "releases/9.9")).Status);
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(app, HttpMethod.Put, "releases/1", "\"1.1\"")).Status);
        Assert.AreEqual(HttpStatusCode.NotFound, (await SendAsync(app, HttpMethod.Put, "releases/99", "\"1.2\"")).Status);
        AssertJson("""[{ "version": "1.1", "publishedOn": "2026-12-23T10:20:30", "downloads": 0, "notes": "l'été" }]""", await GetAsync(app, "releases"));
    }

    [TestMethod]
    public async Task TheExamplesOfThePage_Run()
    {
        await _schema.ExecuteAsync("TRUNCATE release RESTART IDENTITY; INSERT INTO release (version, published_on) VALUES ('1.0', '2026-12-23')",
            TestContext.CancellationToken);
        var (host, app) = await ServeAsync();
        await using var _ = host;
        await using var __ = app;

        Assert.AreEqual("1", await GetAsync(app, "examples/latest"));
        Assert.AreEqual("\"2026-12-23T00:00:00\"", await GetAsync(app, "examples/find/1.0"));
        Assert.AreEqual("null", await GetAsync(app, "examples/find/9.9"));
        Assert.AreEqual("true", await GetAsync(app, "examples/rename/1/1.1"));
        Assert.AreEqual("false", await GetAsync(app, "examples/rename/99/1.2"));
        Assert.AreEqual("1.1", await ScalarAsync("SELECT version FROM release"));
        Assert.AreEqual("false", await GetAsync(app, "examples/default"), "the row is added");
        Assert.AreEqual("true", await GetAsync(app, "examples/default"), "the row is already there");
    }

    [TestMethod]
    public async Task ANote_IsTheSignedInUsers_WhateverItsBodySays_AndAUserWithNoIdHasNone()
    {
        await _schema.ExecuteAsync("TRUNCATE note RESTART IDENTITY", TestContext.CancellationToken);
        var (host, app) = await ServeAsync();
        await using var _ = host;
        await using var __ = app;
        const string Note = """{ "Title": "duck", "Body": "quack", "OwnerId": "0002", "owner_id": "0002" }""";

        Assert.AreEqual(HttpStatusCode.Unauthorized, (await SendAsync(app, HttpMethod.Post, "notes", Note)).Status);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await SendAsync(app, HttpMethod.Post, "notes", Note, TokenOf(("name", "Ada")))).Status);
        var (status, body, location) = await SendAsync(app, HttpMethod.Post, "notes", Note, TokenOf(("oid", "0001")));

        Assert.AreEqual(HttpStatusCode.Created, status, body);
        Assert.AreEqual("/api/notes/1", location?.OriginalString);
        Assert.AreEqual("0001 duck quack", await ScalarAsync("SELECT string_agg(owner_id || ' ' || title || ' ' || body, ',') FROM note"));
    }

    [TestMethod]
    [DataRow(VBExecutionEngine.Compiled)]
    [DataRow(VBExecutionEngine.Interpreter)]
    public async Task EachValueOfRDVBA_IsSentAsItsType_AndReadBack(VBExecutionEngine engine)
    {
        AssertTheMachineIsNotInUtc();
        var (host, app) = await ServeAsync(engine: engine);
        await using var _ = host;
        await using var __ = app;
        var wrong = new List<string>();

        foreach (var (kind, type, value, sent) in new[]
        {
            ("Byte", "Integer", "200", "smallint"),
            ("Integer", "Integer", "-32768", "smallint"),
            ("Long", "Long", "2147483647", "integer"),
            ("LongLong", "LongLong", "9223372036854775807", "bigint"),
            ("LongPtr", "LongLong", "5", "bigint"),
            ("Currency", "Decimal", "0.0001", "numeric"),
            ("Decimal", "Decimal", "1234567890123456789012345.678", "numeric"),
            ("Single", "Single", "1.5", "real"),
            ("Double", "Double", "0.1", "double precision"),
            ("Boolean", "Boolean", "true", "boolean"),
            ("Date", "Date", "\"1776-07-04T10:20:30\"", "timestamp with time zone"),
            ("FirstDate", "Date", "\"0100-01-01T00:00:00\"", "timestamp with time zone"),
            ("Bytes", "Byte()", "[1, 255]", "bytea"),
            ("NoBytes", "Byte()", "[]", "bytea"),
            ("String", "String", "\"caf\\u00e9 '\\\\ @x; DROP TABLE release; --\"", "no type"),
            ("EmptyString", "String", "\"\"", "no type"),
            ("Null", "Null", "null", "no type"),
            ("Empty", "Null", "null", "no type"),
            ("Nothing", "Null", "null", "no type"),
        })
        {
            Compare(wrong, kind, $$"""{ "type": "{{type}}", "value": {{value}}, "sent": "{{sent}}" }""", (await SendAsync(app, HttpMethod.Get,
                $"values/sent/{kind}")).Body);
        }

        Assert.IsEmpty(wrong, string.Join(Environment.NewLine, wrong));
        AssertJson("""{ "type": "Dictionary", "value": { "name": "rdcore", "sizes": [1, 2] } }""", await GetAsync(app, "values/document"));
        Assert.AreEqual("\"duck has 4\"", await GetAsync(app, "values/reading"), "a public variable and a Property Get");
    }

    [TestMethod]
    public async Task EachTypeOfColumn_IsReadAsRDVBAsValue()
    {
        var (host, app) = await ServeAsync();
        await using var _ = host;
        await using var __ = app;
        var wrong = new List<string>();

        foreach (var (name, _, type, value) in Columns)
        {
            Compare(wrong, name, $$"""{ "type": "{{type}}", "value": {{value}} }""", (await SendAsync(app, HttpMethod.Get, $"values/column/{name}")).Body);
        }

        Assert.IsEmpty(wrong, string.Join(Environment.NewLine, wrong));
        var (status, body, _) = await SendAsync(app, HttpMethod.Get, $"values/column/{TooLarge}");
        Assert.AreEqual((HttpStatusCode.InternalServerError, 13), (status, ErrorNumberOf(body)), "a number past the range of a Double");
    }

    [TestMethod]
    public async Task ADateOrTimestampBeforeTheYear100_OrMinusInfinity_IsError6()
    {
        var (host, app) = await ServeAsync();
        await using var _ = host;
        await using var __ = app;
        var wrong = new List<string>();

        foreach (var (name, expression) in TooEarly)
        {
            var (status, body, _) = await SendAsync(app, HttpMethod.Get, $"values/column/{name}");
            if (status != HttpStatusCode.InternalServerError || ErrorNumberOf(body) != 6)
            {
                wrong.Add($"{expression}: expected error 6; got {(int)status} {body}");
            }
        }

        Assert.IsEmpty(wrong, string.Join(Environment.NewLine, wrong));
    }

    // 02:30 on 8 March 2026 does not exist in most of North America, and 23:30 is another day in UTC: a conversion by the machine's zone changes either.
    [TestMethod]
    [DataRow("2026-03-08T02:30:00", "2026-03-08", "02:30:00")]
    [DataRow("2026-07-01T23:30:00", "2026-07-01", "23:30:00")]
    public async Task ADate_IsStoredWithItsOwnDigits_FromAMachineThatIsNotInUtc(string at, string day, string time)
    {
        AssertTheMachineIsNotInUtc();
        await _schema.ExecuteAsync("TRUNCATE moment", TestContext.CancellationToken);
        var (host, app) = await ServeAsync();
        await using var _ = host;
        await using var __ = app;

        var read = await GetAsync(app, $"values/moment?at={Uri.EscapeDataString(at)}");

        Assert.AreEqual($"{day} {time}|{day} {time}|{day}|{time}", await ScalarAsync(
            "SELECT to_char(tz AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS') || '|' || to_char(ts, 'YYYY-MM-DD HH24:MI:SS') || '|' "
            + "|| to_char(d, 'YYYY-MM-DD') || '|' || t::text FROM moment"));
        AssertJson($$"""{ "tz": "{{at}}", "ts": "{{at}}", "d": "{{day}}T00:00:00", "t": "1899-12-30T{{time}}" }""", read);
    }

    [TestMethod]
    [DataRow(VBExecutionEngine.Compiled)]
    [DataRow(VBExecutionEngine.Interpreter)]
    public async Task ACallThatIsNotSent_IsItsError_AndNoRowChanges(VBExecutionEngine engine)
    {
        var (host, app) = await ServeAsync(engine: engine);
        await using var _ = host;
        await using var __ = app;
        var wrong = new List<string>();

        foreach (var (reason, number) in new[]
        {
            ("Missing", 449), ("LeftOut", 449), ("Nothing", 449), ("NoOwner", 449), ("TwoKeys", 457), ("Object", 13), ("Array", 13), ("Collection", 13),
            ("Unreadable", 5), ("NullCharacter", -2147217495), ("NoJsonValue", 13), ("PropertyGet", -2147220991),
        })
        {
            var body = (await SendAsync(app, HttpMethod.Get, $"calls/refused/{reason}")).Body;
            if (!body.StartsWith($"\"{number} ", StringComparison.Ordinal))
            {
                wrong.Add($"{reason}: expected {number}; got {body}");
            }
        }

        Assert.IsEmpty(wrong, string.Join(Environment.NewLine, wrong));
        Assert.AreEqual("\"-2147217495 RDWeb\"", await GetAsync(app, "calls/refused/NullCharacter"), "the source of a DataError");
        Assert.AreEqual("3", await ScalarAsync("SELECT count(*) FROM item"));
        Assert.AreEqual("2", await GetAsync(app, "calls/named/declared"), "named arguments");
        Assert.AreEqual("2", await GetAsync(app, "calls/named/reversed"), "named arguments, the parameters first");
    }

    [TestMethod]
    [DataRow(VBExecutionEngine.Compiled, ExecutionPolicyMode.Allow)]
    [DataRow(VBExecutionEngine.Compiled, ExecutionPolicyMode.Block)]
    [DataRow(VBExecutionEngine.Compiled, ExecutionPolicyMode.Halt)]
    [DataRow(VBExecutionEngine.Interpreter, ExecutionPolicyMode.Allow)]
    [DataRow(VBExecutionEngine.Interpreter, ExecutionPolicyMode.Block)]
    [DataRow(VBExecutionEngine.Interpreter, ExecutionPolicyMode.Halt)]
    public async Task ThePolicysNetworkRule_DecidesEachWayToCallExecute(VBExecutionEngine engine, ExecutionPolicyMode mode)
    {
        await _schema.ExecuteAsync("TRUNCATE reached", TestContext.CancellationToken);
        var (host, app) = await ServeAsync(engine: engine, network: mode);
        await using var _ = host;
        await using var __ = app;

        foreach (var how in new[] { "typed", "Object", "CallByName", "With" })
        {
            var (status, body, _) = await SendAsync(app, HttpMethod.Get, $"calls/reach/{how}");
            if (mode is ExecutionPolicyMode.Halt)
            {
                Assert.AreEqual(HttpStatusCode.InternalServerError, status, $"{how}: {body}");
                Assert.Contains("VBR50003", body);
            }
            else
            {
                Assert.AreEqual(mode is ExecutionPolicyMode.Allow ? "0" : "70", body, how);
            }
        }

        Assert.AreEqual(mode is ExecutionPolicyMode.Allow ? "4" : "0", await ScalarAsync("SELECT count(*) FROM reached"), "the commands the server ran");
    }

    // the action's handler would answer the error 18 the call raises: it never runs. The one machine serves the next request.
    [TestMethod]
    [DataRow(true, DisplayName = "at the request's deadline")]
    [DataRow(false, DisplayName = "when its client leaves")]
    public async Task TheRunsEnd_EndsItsCommandOnTheServer_AsABreak_AndTheMachineServesTheNextRequest(bool atDeadline)
    {
        var (host, app) = await ServeAsync(InAnotherZone(settings => settings.CommandTimeout = 0), args:
            ["--RDWeb:Pool:MinMachines", "1", "--RDWeb:Pool:MaxMachines", "1", "--RDWeb:Pool:RequestTimeout", atDeadline ? "00:00:05" : "00:05:00"]);
        await using var _ = host;
        await using var __ = app;
        using var client = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);

        var request = app.Client.GetAsync("api/calls/wait", client.Token);
        Assert.IsTrue(await _schema.IsRunningAsync(true, TestContext.CancellationToken), "the premise: the server runs the command");
        if (atDeadline)
        {
            using var response = await request;
            var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);

            Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode, $"the run did not complete, and no handler answered: {body}");
            Assert.IsNull(ErrorNumberOf(body), "a break, not a run-time error");
            Assert.AreNotEqual(RDCore.Web.RDWebResources.Pool_MachineDidNotStop, (string?)JsonNode.Parse(body)!["detail"], "the machine stopped at the break");
        }
        else
        {
            await client.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => request);
        }

        Assert.IsFalse(await _schema.IsRunningAsync(false, TestContext.CancellationToken), "the server still runs the command");
        Assert.AreEqual("2", await GetAsync(app, "calls/named/declared"));
    }

    [TestMethod]
    [DataRow("Production")]
    [DataRow("Development")]
    public async Task AnErrorTheProgramDoesNotHandle_TellsItsNumberInDevelopmentOnly_AndNeverTheValueNorTheServer(string environment)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var closed = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var (host, app) = await ServeAsync(environment: environment);
        await using var _ = host;
        await using var __ = app;
        var (downHost, down) = await ServeAsync(
            $"Host=127.0.0.1;Port={closed};Username=user_Secret;Password=pw_Secret;Database=db_Secret", environment: environment);
        await using var ___ = downHost;
        await using var ____ = down;

        var invalid = await SendAsync(app, HttpMethod.Get, "values/uuid/value_Secret");
        var unavailable = await SendAsync(down, HttpMethod.Get, "releases/1.0");
        var handled = await SendAsync(down, HttpMethod.Get, "releases");

        var isTold = environment == "Development";
        Assert.AreEqual((HttpStatusCode.InternalServerError, isTold ? (int?)-2147217495 : null), (invalid.Status, ErrorNumberOf(invalid.Body)),
            "dataInvalidValue");
        Assert.AreEqual((HttpStatusCode.InternalServerError, isTold ? (int?)-2147217503 : null), (unavailable.Status, ErrorNumberOf(unavailable.Body)),
            "dataUnavailable");
        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, handled.Status, handled.Body);
        foreach (var body in new[] { invalid.Body, unavailable.Body, handled.Body })
        {
            Assert.DoesNotContain("_Secret", body);
            Assert.DoesNotContain("127.0.0.1", body);
            Assert.DoesNotContain("22P02", body);
        }
    }

    // the premise of the tests of a Date: in a zone that is UTC, a conversion by the machine's zone would change nothing.
    private static void AssertTheMachineIsNotInUtc()
        => Assert.AreNotEqual(TimeSpan.Zero, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 7, 1, 23, 30, 0)),
            $"This test needs a machine whose time zone is not UTC, and this one's is {TimeZoneInfo.Local.Id}: on Linux, set the environment variable TZ to "
                + "America/Toronto.");

    private static void AssertJson(string expected, string actual)
        => Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)), $"expected {expected}; got {actual}");

    private static void Compare(List<string> wrong, string what, string expected, string actual)
    {
        if (actual.Length == 0 || !JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)))
        {
            wrong.Add($"{what}: expected {expected}; got {actual}");
        }
    }
}
