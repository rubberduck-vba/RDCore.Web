using Npgsql;
using RDCore.Web.Runtime.Data;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Runtime.Data;

/// <summary>
/// Execute (<see cref="RDWebDatabase"/>) on a real PostgreSQL server: how each type is read and each value is sent, what is refused, how each failure ends,
/// and what a command leaves for the next. The rules are those of the documentation's page on databases, as it states them. An integration test, in the
/// Slow and Database categories: it needs the server that the environment variable <c>RDWEB_TEST_POSTGRESQL</c> names, by a connection string whose user
/// may create a schema, an extension and a role, and fails without it. PostgreSQL 18 is the version CI runs. A server for one run, with a password of your own:
/// <c>docker run --rm -e POSTGRES_PASSWORD=... -p 127.0.0.1:5432:5432 postgres:18</c>.
/// </summary>
[TestClass]
[TestCategory("Slow")]
[TestCategory("Database")]
public sealed class RDWebDatabaseIntegrationTests
{
    private const string Tables = """
        CREATE EXTENSION IF NOT EXISTS citext SCHEMA public;
        CREATE TYPE mood AS ENUM ('sad', 'glad');
        CREATE TYPE pair AS (a integer, b integer);
        CREATE TABLE own (
            c_bool boolean, c_small smallint, c_int integer, c_big bigint, c_real real, c_double double precision, c_numeric numeric, c_text text,
            c_short varchar(3), c_uuid uuid, c_date date, c_time time, c_ts timestamp, c_tz timestamptz, c_bytes bytea, c_json json, c_jsonb jsonb,
            c_mood mood);
        CREATE TABLE item (id integer CONSTRAINT item_key PRIMARY KEY, n integer NOT NULL CONSTRAINT item_positive CHECK (n > 0));
        CREATE TABLE part (item_id integer CONSTRAINT part_item REFERENCES item);
        CREATE TABLE booking (during int4range, CONSTRAINT booking_once EXCLUDE USING gist (during WITH &&));
        """;

    // a text no server's message has unless it quotes a value.
    private const string Recognisable = "value_Secret7";

    private static PostgreSqlSchema _schema = null!;

    public TestContext TestContext { get; set; } = null!;

    [ClassInitialize]
    public static async Task CreateSchema(TestContext context) => _schema = await PostgreSqlSchema.CreateAsync(Tables, context.CancellationToken);

    [ClassCleanup]
    public static async Task DropSchema()
    {
        if (_schema is not null)
        {
            await _schema.DisposeAsync();
        }
    }

    [TestInitialize]
    public async Task FillTables()
        => await _schema.ExecuteAsync("TRUNCATE own, item, part, booking; INSERT INTO item VALUES (1, 10), (2, 20), (3, 30)", TestContext.CancellationToken);

    private static RDWebDatabases Databases(string connectionString, int maxRows = 100)
        => new(RDWebDataOptionsTests.Options(("site:Provider", "PostgreSQL"), ("site:ConnectionString", connectionString), ("site:MaxRows", $"{maxRows}")),
            null);

    private static RDWebDatabase Site(RDWebDatabases databases)
        => databases.Find("site", out var wrong) ?? throw new AssertFailedException(wrong);

    private RDWebDataOutcome Run(RDWebDatabase database, string sql, JsonObject? parameters = null)
        => database.Execute(sql, parameters, TestContext.CancellationToken);

    private static JsonObject X(JsonNode? value) => new() { ["X"] = value };

    private static JsonNode Moment(string text) => JsonValue.Create(DateTime.Parse(text, CultureInfo.InvariantCulture));

    private static JsonNode Bytes(params byte[] bytes) => JsonValue.Create<byte[]>(bytes)!;

    // a leaf by its .NET type and its value, and any other JSON as its text.
    private static string Described(JsonNode? value)
    {
        if (value is null)
        {
            return "null";
        }

        if (value is not JsonValue leaf || !leaf.TryGetValue<object>(out var held) || held is JsonElement)
        {
            return $"json {value.ToJsonString()}";
        }

        var text = held switch
        {
            byte[] bytes => Convert.ToHexString(bytes),
            DateTime moment => moment.ToString("yyyy-MM-dd HH:mm:ss.FFFFFF", CultureInfo.InvariantCulture),
            _ => Convert.ToString(held, CultureInfo.InvariantCulture),
        };
        return $"{held.GetType().Name} {text}";
    }

    // the value of the column v of the first row, or how the command ended: a DataError, or the number of a VBA error.
    private static string Described(RDWebDataOutcome outcome)
        => outcome.IsCancelled ? "cancelled"
            : outcome.Error is { } error ? $"{error}"
            : outcome.Rows is not { } rows ? $"error {outcome.Number}"
            : rows.Count == 0 ? "no rows"
            : rows.TryGet(0, "v", out var value) ? Described(value) : "no column v";

    // every row runs before any is asserted, so that a failure lists each one that is not as the page says.
    private void AssertEach(RDWebDatabase database, IEnumerable<(string Sql, JsonObject? Parameters, string Expected)> rows)
    {
        var wrong = new List<string>();
        foreach (var (sql, parameters, expected) in rows)
        {
            var outcome = Run(database, sql, parameters);
            if (Described(outcome) is var actual && actual != expected)
            {
                wrong.Add($"{sql} with {parameters?.ToJsonString() ?? "nothing"}: expected {expected}; got {actual} [{outcome.Verbose}{outcome.Detail}]");
            }
        }

        Assert.IsEmpty(wrong, string.Join(Environment.NewLine, wrong));
    }

    [TestMethod]
    public void EachType_IsReadAsItsValue()
    {
        using var databases = Databases(_schema.ConnectionString());

        AssertEach(Site(databases), new (string Value, string Expected)[]
        {
            ("true", "Boolean True"),
            ("(-32768)::smallint", "Int16 -32768"),
            ("2147483647", "Int32 2147483647"),
            ("9223372036854775807", "Int64 9223372036854775807"),
            ("1.5::real", "Single 1.5"),
            ("0.1::double precision", "Double 0.1"),
            ("1234567890123456789012345.678", "Decimal 1234567890123456789012345.678"),
            ("12.34::numeric::money", "Decimal 12.34"),
            ("'caf\u00e9 \U0001F986'::text", "String caf\u00e9 \U0001F986"),
            ("'abc'::varchar(3)", "String abc"),
            ("'ab'::char(3)", "String ab "),
            ("'0F8FAD5B-D9CB-469F-A165-70867728950E'::uuid", "Guid 0f8fad5b-d9cb-469f-a165-70867728950e"),
            ("'item'::name", "String item"),
            ("'<a>1</a>'::xml", "String <a>1</a>"),
            ("'Ab'::citext", "String Ab"),
            ("'sad'::mood", "String sad"),
            (@"'\x01ff'::bytea", "Byte[] 01FF"),
            ("'2026-12-23'::date", "DateTime 2026-12-23 00:00:00"),
            ("'infinity'::date", "DateTime 9999-12-31 00:00:00"),
            ("'10:20:30'::time", "TimeSpan 10:20:30"),
            ("'2026-12-23 10:20:30.123456'::timestamp", "DateTime 2026-12-23 10:20:30.123456"),
            ("'2026-12-23 10:20:30-05'::timestamptz", "DateTime 2026-12-23 15:20:30"),
            ("""'{"a": [1, null]}'::json""", """json {"a":[1,null]}"""),
            ("""'{"a": [1, null]}'::jsonb""", """json {"a":[1,null]}"""),
            ("'null'::jsonb", "null"),
            ("pg_sleep(0)", "null"),
            ("NULL::integer", "null"),
        }.Select(row => ($"SELECT {row.Value} AS v", (JsonObject?)null, row.Expected)));
    }

    [TestMethod]
    public void AValueOutOfRange_IsError6_AndAColumnOfAnyOtherType_IsError13_NamingTheColumnAndItsType()
    {
        using var databases = Databases(_schema.ConnectionString());
        var database = Site(databases);

        AssertEach(database, new[]
        {
            "'NaN'::numeric", "123456789012345678901234567890::numeric", "0.123456789012345678901234567890::numeric", "'infinity'::timestamp",
            "'infinity'::timestamptz",
        }.Select(value => ($"SELECT {value} AS v", (JsonObject?)null, "error 6")));
        foreach (var (value, type) in new[]
        {
            ("'1 day'::interval", "interval"), ("'10:20:30+00'::timetz", "time with time zone"), ("ARRAY[1, 2]", "integer[]"),
            ("'[1,5)'::int4range", "int4range"), ("'10.0.0.1'::inet", "inet"), ("ROW(1, 2)::pair", "pair"),
        })
        {
            var outcome = Run(database, $"SELECT {value} AS v");

            Assert.AreEqual("error 13", Described(outcome), $"{type} {outcome.Verbose}");
            Assert.Contains("'v'", outcome.Detail);
            Assert.Contains(type, outcome.Detail);
        }
    }

    // pg_typeof says what the server was told the parameter is.
    [TestMethod]
    public void EachValue_IsSentAsItsType_AndComesBackEqual()
    {
        using var databases = Databases(_schema.ConnectionString());
        var database = Site(databases);
        var wrong = new List<string>();

        foreach (var (value, type, expected) in new (JsonNode, string, string)[]
        {
            (JsonValue.Create((byte)200), "smallint", "Int16 200"),
            (JsonValue.Create(short.MinValue), "smallint", "Int16 -32768"),
            (JsonValue.Create(int.MinValue), "integer", "Int32 -2147483648"),
            (JsonValue.Create(long.MinValue), "bigint", "Int64 -9223372036854775808"),
            (JsonValue.Create(long.MaxValue), "bigint", "Int64 9223372036854775807"),
            (JsonValue.Create(0.0001m), "numeric", "Decimal 0.0001"),
            (JsonValue.Create(-922337203685477.5808m), "numeric", "Decimal -922337203685477.5808"),
            (JsonValue.Create(1234567890123456789012345.678m), "numeric", "Decimal 1234567890123456789012345.678"),
            (JsonValue.Create(0.1f), "real", "Single 0.1"),
            (JsonValue.Create(double.MaxValue), "double precision", "Double 1.7976931348623157E+308"),
            (JsonValue.Create(true), "boolean", "Boolean True"),
            (Moment("1776-07-04 10:20:30"), "timestamp with time zone", "DateTime 1776-07-04 10:20:30"),
            (Bytes(1, 255), "bytea", "Byte[] 01FF"),
            (Bytes(), "bytea", "Byte[] "),
        })
        {
            var outcome = Run(database, "SELECT @X AS v, pg_typeof(@X)::text AS type", X(value));
            JsonNode? sent = null;
            outcome.Rows?.TryGet(0, "type", out sent);
            var (back, told) = (Described(outcome), (string?)sent);
            if (back != expected || told != type)
            {
                wrong.Add($"expected {expected}, {type}; got {back}, {told} [{outcome.Verbose}{outcome.Detail}]");
            }
        }

        Assert.IsEmpty(wrong, string.Join(Environment.NewLine, wrong));
    }

    [TestMethod]
    public void AValue_InAPlaceOfAnotherType_IsConvertedOrRefusedByTheServer()
    {
        using var databases = Databases(_schema.ConnectionString());

        AssertEach(Site(databases),
        [
            // whole numbers: to another number by the server, and compared with a text only with a cast.
            Stored("c_big", (short)7, "Int64 7"),
            Stored("c_numeric", 7L, "Decimal 7"),
            Stored("c_small", 40000, "dataInvalidValue"),
            ("SELECT '7'::text = @X AS v", X((short)7), "dataCommandFailed"),
            ("SELECT '7'::text = @X::text AS v", X((short)7), "Boolean True"),

            // an exact decimal is rounded by an integer column; a double is compared with a numeric in double precision.
            Stored("c_int", 2.5m, "Int32 3"),
            Stored("c_numeric", 0.25, "Decimal 0.25"),
            ("SELECT 0.1000000000000000000001::numeric = @X AS v", X(0.1), "Boolean True"),
            ("SELECT 0.1000000000000000000001::numeric = @X AS v", X(0.1m), "Boolean False"),
            Stored("c_int", true, "dataCommandFailed"),

            // a text is read as a quoted literal is.
            Stored("c_int", "7", "Int32 7"),
            Stored("c_numeric", "1.5", "Decimal 1.5"),
            Stored("c_uuid", "0f8fad5b-d9cb-469f-a165-70867728950e", "Guid 0f8fad5b-d9cb-469f-a165-70867728950e"),
            Stored("c_date", "2026-12-23", "DateTime 2026-12-23 00:00:00"),
            Stored("c_bool", "yes", "Boolean True"),
            Stored("c_json", """{"a":1}""", """json {"a":1}"""),
            Stored("c_jsonb", """{"a":1}""", """json {"a":1}"""),
            Stored("c_mood", "sad", "String sad"),
            ("SELECT 7 = @X AS v", X("7"), "Boolean True"),
            ("SELECT '0f8fad5b-d9cb-469f-a165-70867728950e'::uuid = @X AS v", X("0F8FAD5B-D9CB-469F-A165-70867728950E"), "Boolean True"),
            ("SELECT '2026-12-23'::date = @X AS v", X("2026-12-23"), "Boolean True"),
            ("SELECT true = @X AS v", X("yes"), "Boolean True"),
            ("""SELECT '{"a":1}'::jsonb = @X AS v""", X("""{ "a": 1 }"""), "Boolean True"),
            Stored("c_text", "", "String "),
            ("INSERT INTO own (c_text) VALUES (NULLIF(@X, '')) RETURNING c_text AS v", X(""), "null"),

            // a text that is not one of the type, or does not fit.
            Stored("c_int", "seven", "dataInvalidValue"),
            Stored("c_int", "3000000000", "dataInvalidValue"),
            Stored("c_uuid", "seven", "dataInvalidValue"),
            Stored("c_date", "seven", "dataInvalidValue"),
            Stored("c_date", "2026-02-30", "dataInvalidValue"),
            Stored("c_bool", "seven", "dataInvalidValue"),
            Stored("c_jsonb", "{", "dataInvalidValue"),
            Stored("c_short", "seven", "dataInvalidValue"),
            ("SELECT count(*)::int AS v FROM (SELECT 1 FROM item LIMIT @X) AS given", X(2), "Int32 2"),
            ("SELECT count(*)::int AS v FROM (SELECT 1 FROM item LIMIT @X) AS given", X(-1), "dataInvalidValue"),

            // a time is compared with a date only with a cast.
            ("SELECT '10:20:30'::time = @X AS v", X(Moment("2026-12-23 10:20:30")), "dataCommandFailed"),
            ("SELECT '10:20:30'::time = @X::time AS v", X(Moment("2026-12-23 10:20:30")), "Boolean True"),

            // bytes are stored by a text column as their hexadecimal form.
            Stored("c_text", Bytes(1, 255), @"String \x01ff"),
            Stored("c_int", Bytes(1, 255), "dataCommandFailed"),
            Stored("c_jsonb", Bytes(1, 255), "dataCommandFailed"),
        ]);

        static (string, JsonObject?, string) Stored(string column, JsonNode? value, string expected)
            => ($"INSERT INTO own ({column}) VALUES (@X) RETURNING {column} AS v", X(value), expected);
    }

    [TestMethod]
    public void Null_IsStoredByAColumnOfAnyType_AndIsEqualToNoRow()
    {
        using var databases = Databases(_schema.ConnectionString());
        string[] columns =
        [
            "c_bool", "c_small", "c_int", "c_big", "c_real", "c_double", "c_numeric", "c_text", "c_short", "c_uuid", "c_date", "c_time", "c_ts", "c_tz",
            "c_bytes", "c_json", "c_jsonb", "c_mood",
        ];

        AssertEach(Site(databases),
        [
            .. columns.Select(column => ($"INSERT INTO own ({column}) VALUES (@X) RETURNING {column} AS v", (JsonObject?)X(null), "null")),
            ("SELECT count(*)::int AS v FROM (VALUES ('a'), (NULL)) AS given (c) WHERE c = @X", X(null), "Int32 0"),
            ("SELECT count(*)::int AS v FROM (VALUES ('a'), (NULL)) AS given (c) WHERE c IS NOT DISTINCT FROM @X", X(null), "Int32 1"),
            ("SELECT @X::text IS NULL AS v", X(null), "Boolean True"),

            // one name used as two types.
            ("SELECT id AS v FROM item WHERE @X::text IS NULL OR id = @X", X("2"), "dataCommandFailed"),
            ("SELECT id AS v FROM item WHERE @X::text IS NULL OR id = @X::integer", X("2"), "Int32 2"),
        ]);
    }

    [TestMethod]
    public async Task ANameWithNoValue_IsNotSent_AndATextIsStoredAsItIs_WhateverSqlItHas()
    {
        using var databases = Databases(_schema.ConnectionString());
        var database = Site(databases);

        Assert.AreEqual("error 449", Described(Run(database, "DELETE FROM item WHERE id = @id")));
        Assert.AreEqual("3", await _schema.ScalarAsync("SELECT count(*) FROM item WHERE id = @ id", TestContext.CancellationToken),
            "the premise: sent as it is, the condition is true of every row");

        const string Hostile = @"'; DROP TABLE item; -- "" \ $$ @X $1 é";
        Assert.AreEqual($"String {Hostile}", Described(Run(database, "INSERT INTO own (c_text) VALUES (@X) RETURNING c_text AS v", X(Hostile))));
        Assert.AreEqual("3", await _schema.ScalarAsync("SELECT count(*) FROM item", TestContext.CancellationToken));
    }

    // standard_conforming_strings says whether a backslash in an ordinary string takes the character after it: the names are found the same way in both.
    [TestMethod]
    [DataRow("on")]
    [DataRow("off")]
    public void TheNames_AreFoundWhereTheServerFindsThem_WhateverItsSettingForStrings(string standardStrings)
    {
        using var databases = Databases(_schema.ConnectionString(settings => settings.Options = $"-c standard_conforming_strings={standardStrings}"));

        AssertEach(Site(databases), new (string Sql, string Value, string Expected)[]
        {
            ("SELECT current_setting('standard_conforming_strings') || @X AS v", "", $"String {standardStrings}"),
            (@"SELECT 'a_b' LIKE @X ESCAPE E'\\' AS v", @"a\_b", "Boolean True"),
            (@"SELECT 'acb' LIKE @X ESCAPE E'\\' AS v", @"a\_b", "Boolean False"),
            ("SELECT 'it''s @X ' || @X AS v", "me", "String it's @X me"),
            (@"SELECT E'C:\\' || @X AS v", "me", @"String C:\me"),
            ("SELECT E'a\\\\'\n'\\\\b@X' || @X AS v", "me", @"String a\\b@Xme"),
            ("SELECT $q$it's @X $q$ || @X AS v", "me", "String it's @X me"),
            ("SELECT \"@X\" || @X AS v FROM (VALUES ('it is ')) AS given (\"@X\")", "me", "String it is me"),
            ("SELECT /* @X /* ' */ @X */ 'it is ' || @X AS v -- @X '", "me", "String it is me"),
            ("SELECT (@ -5) + @X::integer AS v", "1", "Int32 6"),
            ("SELECT ARRAY[1, 2] <@ ARRAY[1, 2, 3] AND 1 < @X::integer AS v", "5", "Boolean True"),
            ("SELECT (ARRAY[1, 2, 3])[1:2] @> ARRAY[@X::integer] AS v", "3", "Boolean False"),
            ("SELECT @X::text || @x::text || ' :X' AS v", "me", "String meme :X"),
        }.Select(row => (row.Sql, (JsonObject?)X(row.Value), row.Expected)));

        Assert.AreEqual("String me", Described(Run(Site(databases), "SELECT @Été::text AS v", new JsonObject { ["été"] = "me" })));
    }

    [TestMethod]
    public async Task SeveralStatements_MayReturnOneResultSet_AndUseNoParameter()
    {
        using var databases = Databases(_schema.ConnectionString());
        var database = Site(databases);

        Assert.AreEqual("Int32 5", Described(Run(database, "INSERT INTO own (c_int) VALUES (1); SELECT 5 AS v")));
        Assert.AreEqual("1", await _schema.ScalarAsync("SELECT count(*) FROM own", TestContext.CancellationToken));
        Assert.AreEqual("dataCommandFailed", Described(Run(database, "SELECT 1 AS v; SELECT 2 AS v")));
        Assert.AreEqual("dataUniqueViolation", Described(Run(database, "SELECT 1 AS v; INSERT INTO item VALUES (1, 1)")), "a later statement's error");

        var refused = Run(database, "INSERT INTO own (c_text) VALUES (@X); SELECT 1 AS v", X(Recognisable));

        Assert.AreEqual((DataError.dataCommandFailed, "site: 42601 syntax_error"), (refused.Error, refused.Verbose));
        Assert.AreEqual("1", await _schema.ScalarAsync("SELECT count(*) FROM own", TestContext.CancellationToken), "nothing of it ran");
        Assert.AreEqual("Int32 4", Described(Run(database,
            "WITH added AS (INSERT INTO item VALUES (4, @X) RETURNING id) INSERT INTO part SELECT id FROM added RETURNING item_id AS v", X(40))));
    }

    [TestMethod]
    public void Affected_IsTheNumberOfRowsTheCommandChanged()
    {
        using var databases = Databases(_schema.ConnectionString());
        var database = Site(databases);

        foreach (var (sql, count, affected) in new[]
        {
            ("SELECT id FROM item", 3, 0),
            ("INSERT INTO item VALUES (4, 40), (5, 50) RETURNING id", 2, 2),
            ("INSERT INTO item VALUES (4, 40) ON CONFLICT DO NOTHING", 0, 0),
            ("UPDATE item SET n = n + 1 WHERE id <= 3", 0, 3),
            ("UPDATE item SET n = n + 1 WHERE id = 1", 0, 1),
            ("UPDATE item SET n = n + 1 WHERE id = 99", 0, 0),
            ("DELETE FROM item WHERE id > 3", 0, 2),
        })
        {
            var outcome = Run(database, sql);

            Assert.AreEqual((count, affected), (outcome.Rows?.Count, outcome.Rows?.Affected), $"{sql} {outcome.Verbose}");
        }
    }

    // the verbose text is asserted whole: it names the constraint or the column, and has nothing of the server's message or of a value.
    [TestMethod]
    public void AnErrorTheServerRaisesForAValue_IsItsDataError_AndItsVerboseTextHasNoValue()
    {
        using var databases = Databases(_schema.ConnectionString());
        var database = Site(databases);

        foreach (var (sql, value, error, verbose) in new (string, JsonNode?, DataError, string)[]
        {
            ("INSERT INTO item VALUES (@X, 1)", 1, DataError.dataUniqueViolation, "23505 item_key"),
            ("INSERT INTO part VALUES (@X)", 99, DataError.dataForeignKeyViolation, "23503 part_item"),
            ("INSERT INTO item VALUES (9, @X)", -1, DataError.dataConstraintViolation, "23514 item_positive"),
            ("INSERT INTO item VALUES (@X, NULL)", 9, DataError.dataConstraintViolation, "23502 n"),
            ("INSERT INTO booking SELECT int4range(1, @X) FROM generate_series(1, 2)", 5, DataError.dataConstraintViolation, "23P01 booking_once"),
            ("SELECT @X::integer", Recognisable, DataError.dataInvalidValue, "22P02 invalid_text_representation"),
            ("SELECT @X::date", Recognisable, DataError.dataInvalidValue, "22007 invalid_datetime_format"),
            ("SELECT @X::smallint", 40000, DataError.dataInvalidValue, "22003 numeric_value_out_of_range"),
            ("SELECT to_tsquery('english', @X)", $"{Recognisable} {Recognisable}", DataError.dataCommandFailed, "42601 syntax_error"),
            ("SELECT nextval(@X)", Recognisable, DataError.dataCommandFailed, "42P01"),
        })
        {
            var outcome = Run(database, sql, X(value));

            Assert.AreEqual((error, $"site: {verbose}"), (outcome.Error, outcome.Verbose), sql);
        }

        foreach (var (state, error) in new[]
        {
            ("40001", DataError.dataConflict), ("40P01", DataError.dataConflict), ("P0001", DataError.dataCommandFailed),
        })
        {
            var outcome = Run(database, $"DO $$ BEGIN RAISE EXCEPTION '{Recognisable}' USING ERRCODE = '{state}'; END $$");

            Assert.AreEqual((error, $"site: {state}"), (outcome.Error, outcome.Verbose));
        }
    }

    [TestMethod]
    public void AMistakeInTheSql_IsToldInTheServersWords_WithTheParametersByTheirNames()
    {
        using var databases = Databases(_schema.ConnectionString());
        var database = Site(databases);

        var column = Run(database, "SELECT absent FROM item WHERE id = @X", X(1));
        var untyped = Run(database, "SELECT @X IS NULL AS v", X(Recognisable));

        Assert.AreEqual(DataError.dataCommandFailed, column.Error);
        StringAssert.StartsWith(column.Verbose, "site: 42703");
        Assert.Contains("absent", column.Verbose);
        Assert.AreEqual(DataError.dataCommandFailed, untyped.Error);
        StringAssert.StartsWith(untyped.Verbose, "site: 42P18");
        Assert.Contains("@X", untyped.Verbose);
        Assert.DoesNotContain(Recognisable, untyped.Verbose);
    }

    [TestMethod]
    public async Task ACommandPastItsTimeLimit_AndALockThatIsHeld_AreTimeouts()
    {
        using var databases = Databases(_schema.ConnectionString(settings => settings.CommandTimeout = 1));
        var database = Site(databases);
        await using var holder = await _schema.OpenAsync(TestContext.CancellationToken);
        await using var transaction = await holder.BeginTransactionAsync(TestContext.CancellationToken);
        await using var hold = new NpgsqlCommand("SELECT id FROM item WHERE id = 1 FOR UPDATE", holder, transaction);
        await hold.ExecuteNonQueryAsync(TestContext.CancellationToken);

        Assert.AreEqual("dataTimeout", Described(Run(database, "SELECT id AS v FROM item WHERE id = 1 FOR UPDATE NOWAIT")));
        Assert.AreEqual("dataTimeout", Described(Run(database, "SELECT pg_sleep(600) AS v")));
        Assert.AreEqual("Int32 1", Described(Run(database, "SELECT 1 AS v")), "the next command runs");
    }

    [TestMethod]
    public void AServerThatCannotBeReached_OrLeaves_IsUnavailable_AndIsNamedByNoText()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var closed = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var unreachable = Databases($"Host=127.0.0.1;Port={closed};Username=user_Secret;Password=pw_Secret;Database=db_Secret");
        using var absent = Databases(_schema.ConnectionString(settings => settings.Database = "db_Secret"));
        using var databases = Databases(_schema.ConnectionString());

        var refused = Run(Site(unreachable), "SELECT 1 AS v");
        var noDatabase = Run(Site(absent), "SELECT 1 AS v");

        Assert.AreEqual(DataError.dataUnavailable, refused.Error);
        Assert.DoesNotContain("_Secret", refused.Verbose);
        Assert.DoesNotContain("127.0.0.1", refused.Verbose);
        Assert.AreEqual((DataError.dataUnavailable, "site: 3D000"), (noDatabase.Error, noDatabase.Verbose));
        Assert.AreEqual("dataUnavailable", Described(Run(Site(databases), "SELECT pg_terminate_backend(pg_backend_pid()) AS v")), "the connection is lost");
        Assert.AreEqual("Int32 1", Described(Run(Site(databases), "SELECT 1 AS v")), "the next command has a connection of its own");
    }

    // two connections, which the lock makes the pool open: the pool gives the oldest first, so the second command would meet the other closed one if the
    // first failure had not emptied the pool. The first command writes: sent again, its row would be there. An application name of the test's own, so that
    // no connection of another test is counted.
    [TestMethod]
    public async Task ConnectionsTheServerEndedWhileIdle_CostOneCommand_WhichIsNotSentAgain()
    {
        var token = TestContext.CancellationToken;
        var application = $"rdweb_idle_{Guid.NewGuid():N}";
        using var databases = Databases(_schema.ConnectionString(settings => settings.ApplicationName = application));
        var database = Site(databases);

        await using var holder = await _schema.OpenAsync(token);
        await using var hold = new NpgsqlCommand("SELECT pg_advisory_lock(7322)", holder);
        await hold.ExecuteNonQueryAsync(token);
        var waiting = Enumerable.Range(0, 2)
            .Select(_ => Task.Run(() => Run(database, "SELECT pg_advisory_xact_lock_shared(7322) AS v"), token)).ToArray();
        var together = await _schema.AreWaitingAsync(application, 2, token);
        await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(7322)", holder);
        await release.ExecuteNonQueryAsync(token);
        var opened = await Task.WhenAll(waiting);

        Assert.IsTrue(together, $"the two commands never ran together: {string.Join(", ", opened.Select(outcome => Described(outcome)))}");
        Assert.AreEqual("2", await _schema.EndConnectionsAsync(application, token), "the idle connections the server ended");

        var first = Run(database, "INSERT INTO item VALUES (4, 40)");
        var second = Run(database, "SELECT count(*)::int AS v FROM item WHERE id = 4");
        TestContext.WriteLine($"the first command: {first.Verbose}");

        Assert.AreEqual("dataUnavailable", Described(first), first.Verbose);
        Assert.AreEqual("Int32 0", Described(second), "the next command has a connection of its own, and the first was not sent again");
    }

    // the lock holds both commands at the server at once, so neither has ended when the other starts.
    [TestMethod]
    public async Task TwoCommandsAtTheSameTime_HaveEachItsOwnValuesAndRows()
    {
        var token = TestContext.CancellationToken;
        var application = $"rdweb_two_{Guid.NewGuid():N}";
        using var databases = Databases(_schema.ConnectionString(settings => settings.ApplicationName = application));
        var database = Site(databases);

        await using var holder = await _schema.OpenAsync(token);
        await using var hold = new NpgsqlCommand("SELECT pg_advisory_lock(7323)", holder);
        await hold.ExecuteNonQueryAsync(token);
        var waiting = new[] { 1, 2 }.Select(id => Task.Run(() => Run(database,
            "SELECT pg_advisory_xact_lock_shared(7323), n AS v FROM item WHERE id = @Id", new JsonObject { ["Id"] = id }), token)).ToArray();
        var together = await _schema.AreWaitingAsync(application, 2, token);
        await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(7323)", holder);
        await release.ExecuteNonQueryAsync(token);
        var answers = await Task.WhenAll(waiting);
        var told = string.Join(", ", answers.Select(outcome => $"{Described(outcome)} {outcome.Verbose}{outcome.Detail}"));

        Assert.IsTrue(together, $"the two commands never ran together: {told}");
        CollectionAssert.AreEqual(new[] { "Int32 10", "Int32 20" }, answers.Select(outcome => Described(outcome)).ToArray(), told);
    }

    // a role of the test's own, which may read one table and change none. The refusal is not a mistake of the text, so the server's message is not told.
    [TestMethod]
    public async Task ARoleWithoutTheRight_IsRefusedAsAFailedCommand_WithoutTheServersMessage()
    {
        var token = TestContext.CancellationToken;
        var role = $"rdweb_reader_{Guid.NewGuid():N}";
        var password = $"{Guid.NewGuid():N}";
        await _schema.ExecuteAsync($"CREATE ROLE {role} LOGIN PASSWORD '{password}'", token);
        try
        {
            await _schema.ExecuteAsync($"GRANT USAGE ON SCHEMA {_schema.Name} TO {role}; GRANT SELECT ON item TO {role}", token);
            using var databases = Databases(_schema.ConnectionString(settings =>
            {
                settings.Username = role;
                settings.Password = password;
            }));
            var database = Site(databases);

            Assert.AreEqual("Int32 3", Described(Run(database, "SELECT count(*)::int AS v FROM item")), "the premise: the role reads the table");

            var refused = Run(database, "DELETE FROM item");

            Assert.AreEqual((DataError.dataCommandFailed, "site: 42501 insufficient_privilege"), (refused.Error, refused.Verbose));
            Assert.AreEqual("3", await _schema.ScalarAsync("SELECT count(*) FROM item", token));
        }
        finally
        {
            await _schema.ExecuteAsync($"DROP OWNED BY {role}; DROP ROLE {role}", CancellationToken.None);
        }
    }

    // the command would return two thousand million rows: one that read them to their end would not end here.
    [TestMethod]
    public void MoreRowsThanMaxRows_IsAnError_AndTheRestIsNotRead()
    {
        using var databases = Databases(_schema.ConnectionString(), maxRows: 2);
        var database = Site(databases);

        Assert.AreEqual(2, Run(database, "SELECT generate_series(1, 2) AS v").Rows?.Count);
        Assert.AreEqual("dataTooManyRows", Described(Run(database, "SELECT generate_series(1, 2000000000) AS v")));
        Assert.AreEqual("Int32 1", Described(Run(database, "SELECT 1 AS v")), "the next command runs");
    }

    [TestMethod]
    public void TheLibrarysSettings_WinOverTheConnectionStrings_ItsOptionsIncluded()
    {
        using var databases = Databases(_schema.ConnectionString(settings =>
        {
            settings.Timezone = "Asia/Tokyo";
            settings.ClientEncoding = "LATIN1";
            settings.Options = "-c TimeZone=America/Toronto -c client_encoding=LATIN1";
            settings.ApplicationName = null;
        }));

        AssertEach(Site(databases),
        [
            ("SELECT current_setting('TimeZone') AS v", null, "String UTC"),
            ("SELECT current_setting('client_encoding') AS v", null, "String UTF8"),
            ("SELECT current_setting('application_name') AS v", null, "String RDWeb"),
        ]);
    }

    // one connection, which the pool gives to each command in turn.
    [TestMethod]
    public async Task WhatACommandLeavesInItsSession_IsGoneForTheNext_AndALockIsHeldUntilThen()
    {
        const string TakeLock = "SELECT pg_try_advisory_xact_lock(7321)";
        using var databases = Databases(_schema.ConnectionString(settings => settings.MaxPoolSize = 1));
        var database = Site(databases);
        var session = Described(Run(database, "SELECT pg_backend_pid() AS v"));

        Assert.IsNotNull(Run(database, "SET TimeZone = 'Asia/Tokyo'").Rows);
        Assert.AreEqual("String UTC", Described(Run(database, "SELECT current_setting('TimeZone') AS v")));

        Assert.IsNotNull(Run(database, "BEGIN; INSERT INTO own (c_int) VALUES (1)").Rows);
        Assert.AreEqual("Int32 0", Described(Run(database, "SELECT count(*)::int AS v FROM own")), "a transaction left open is rolled back");

        Assert.IsNotNull(Run(database, "CREATE TEMPORARY TABLE left_behind (n integer)").Rows);
        Assert.AreEqual("null", Described(Run(database, "SELECT to_regclass('pg_temp.left_behind')::text AS v")));

        Assert.IsNotNull(Run(database, "SELECT pg_advisory_lock(7321) AS v").Rows);
        Assert.AreEqual("False", await _schema.ScalarAsync(TakeLock, TestContext.CancellationToken), "held by the idle connection");
        Assert.AreEqual(session, Described(Run(database, "SELECT pg_backend_pid() AS v")), "every command had the same connection");
        Assert.AreEqual("True", await _schema.ScalarAsync(TakeLock, TestContext.CancellationToken), "let go of by the connection's next command");
    }

    [TestMethod]
    public async Task TheRunsCancellation_EndsTheCommandOnTheServer()
    {
        using var databases = Databases(_schema.ConnectionString(settings => settings.CommandTimeout = 0));
        var database = Site(databases);
        using var run = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);

        var execution = Task.Run(() => database.Execute("SELECT pg_sleep(600) AS v", null, run.Token), TestContext.CancellationToken);
        var ran = await _schema.IsRunningAsync(true, TestContext.CancellationToken);
        await run.CancelAsync();
        var outcome = await execution;

        Assert.IsTrue(ran, $"the server never ran the command: {Described(outcome)}");
        Assert.AreEqual("cancelled", Described(outcome));
        Assert.IsFalse(await _schema.IsRunningAsync(false, TestContext.CancellationToken), "the server still runs the command");
        Assert.AreEqual("Int32 1", Described(Run(database, "SELECT 1 AS v")), "the next command runs");
    }
}
