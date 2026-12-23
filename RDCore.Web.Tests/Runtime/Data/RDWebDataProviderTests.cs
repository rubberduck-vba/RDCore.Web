using Npgsql;
using NpgsqlTypes;
using RDCore.Web.Runtime.Data;
using System.Collections;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Runtime.Data;

/// <summary>
/// The PostgreSQL provider (<see cref="RDWebDataProvider"/>): the settings it forces, the error each failure is, and the columns it reads.
/// </summary>
[TestClass]
public sealed class RDWebDataProviderTests
{
    private static readonly RDWebDataProvider Provider = RDWebDataProvider.PostgreSql;

    [TestMethod]
    public void TheForcedSettings_WinOverTheConnectionString()
    {
        var settings = new NpgsqlConnectionStringBuilder(Provider.Settings(
            "Host=db;Timezone=Europe/Paris;Include Error Detail=true;Log Parameters=true;Persist Security Info=true;Enlist=true;Command Timeout=7;"
            + "Client Encoding=SJIS;Encoding=iso-8859-1"));

        Assert.AreEqual(("UTC", false, false, false, false, "RDWeb", 7), (settings.Timezone, settings.IncludeErrorDetail, settings.LogParameters,
            settings.PersistSecurityInfo, settings.Enlist, settings.ApplicationName, settings.CommandTimeout));
        Assert.AreEqual(("UTF8", "UTF8"), (settings.ClientEncoding, settings.Encoding));
        Assert.AreEqual("mine", new NpgsqlConnectionStringBuilder(Provider.Settings("Host=db;Application Name=mine")).ApplicationName);
    }

    [TestMethod]
    [DataRow("08006", -2147217503)]
    [DataRow("57P01", -2147217503)]
    [DataRow("57P02", -2147217503)]
    [DataRow("57P03", -2147217503)]
    [DataRow("57014", -2147217502)]
    [DataRow("55P03", -2147217502)]
    [DataRow("42601", -2147217501)]
    [DataRow("23505", -2147217499)]
    [DataRow("23503", -2147217498)]
    [DataRow("23514", -2147217497)]
    [DataRow("23502", -2147217497)]
    [DataRow("23P01", -2147217497)]
    [DataRow("40001", -2147217496)]
    [DataRow("40P01", -2147217496)]
    [DataRow("22P02", -2147217495)]
    [DataRow("22007", -2147217495)]
    [DataRow("22008", -2147217495)]
    [DataRow("22003", -2147217495)]
    [DataRow("22001", -2147217495)]
    [DataRow("22021", -2147217495)]
    [DataRow("22P05", -2147217495)]
    [DataRow("2201W", -2147217495)]
    [DataRow("2201X", -2147217495)]
    [DataRow("22012", -2147217501)]
    public void AServersError_IsTheNumberOfItsSqlState(string state, int number)
        => Assert.AreEqual(number, (int)Provider.ErrorOf(new PostgresException("refused", "ERROR", "ERROR", state)));

    [TestMethod]
    public void AFailureOfTheClient_IsATimeoutALostConnectionOrAFailedCommand()
    {
        Assert.AreEqual(DataError.dataTimeout, Provider.ErrorOf(new NpgsqlException("read", new TimeoutException())));
        Assert.AreEqual(DataError.dataUnavailable, Provider.ErrorOf(new NpgsqlException("read", new IOException())));
        Assert.AreEqual(DataError.dataUnavailable, Provider.ErrorOf(new NpgsqlException("read", new SocketException())));
        Assert.AreEqual(DataError.dataCommandFailed, Provider.ErrorOf(new InvalidOperationException()));
    }

    private static NpgsqlParameter Parameter(object? value)
    {
        var parameter = Provider.Parameter(value) as NpgsqlParameter;
        Assert.IsNotNull(parameter, $"{value?.GetType().Name} is sent");
        Assert.AreEqual(string.Empty, parameter.ParameterName, "a parameter is sent by its position");
        return parameter;
    }

    [TestMethod]
    public void AValue_IsSentInItsOwnType()
    {
        foreach (var (value, type) in new (object, NpgsqlDbType)[]
        {
            (true, NpgsqlDbType.Boolean),
            ((short)7, NpgsqlDbType.Smallint),
            (7, NpgsqlDbType.Integer),
            (long.MaxValue, NpgsqlDbType.Bigint),
            (1234567890123.4567m, NpgsqlDbType.Numeric),
            (1.5f, NpgsqlDbType.Real),
            (1.5d, NpgsqlDbType.Double),
            (new byte[] { 1, 2 }, NpgsqlDbType.Bytea),
            // read by the server as a quoted literal is, in the type its place needs.
            ("it's 7", NpgsqlDbType.Unknown),
            (string.Empty, NpgsqlDbType.Unknown),
        })
        {
            var parameter = Parameter(value);

            Assert.AreEqual(type, parameter.NpgsqlDbType);
            Assert.AreEqual(value, parameter.Value);
        }

        var small = Parameter((byte)200);
        Assert.AreEqual((NpgsqlDbType.Smallint, (object?)(short)200), (small.NpgsqlDbType, small.Value));
    }

    [TestMethod]
    [DataRow(DateTimeKind.Unspecified)]
    [DataRow(DateTimeKind.Local)]
    public void ADate_KeepsItsDigits_AsUtc(DateTimeKind kind)
    {
        var parameter = Parameter(new DateTime(2026, 12, 23, 9, 30, 15, kind));

        Assert.AreEqual(NpgsqlDbType.TimestampTz, parameter.NpgsqlDbType);
        var sent = (DateTime)parameter.Value!;
        Assert.AreEqual((new DateTime(2026, 12, 23, 9, 30, 15), DateTimeKind.Utc), (sent, sent.Kind));
    }

    [TestMethod]
    public void NoValue_IsNullWithNoType()
    {
        var parameter = Parameter(null);

        Assert.AreEqual(((object?)DBNull.Value, NpgsqlDbType.Unknown), (parameter.Value, parameter.NpgsqlDbType));
    }

    [TestMethod]
    public void AValueOfAnotherType_IsNotSent() => Assert.IsNull(Provider.Parameter(new object()));

    // the server's message can quote a value, unless it comes from reading the text, which holds none.
    [TestMethod]
    [DataRow("42703", 8, null, "42703: refused @Id, @Name, $3 and a$1", DisplayName = "at a position of the text")]
    [DataRow("42P18", 0, null, "42P18: refused @Id, @Name, $3 and a$1", DisplayName = "a parameter with no type")]
    [DataRow("42601", 0, null, "42601 syntax_error", DisplayName = "at no position, as to_tsquery's")]
    [DataRow("42P01", 8, "PL/pgSQL function f()", "42P01", DisplayName = "in a function")]
    [DataRow("22P02", 8, null, "22P02 invalid_text_representation", DisplayName = "a value that doesn't fit")]
    [DataRow("P0001", 0, null, "P0001", DisplayName = "raised by a function")]
    public void TheServersMessage_IsToldForAMistakeInTheTextOnly(string state, int position, string? where, string reason)
        => Assert.AreEqual(reason, Provider.Reason(
            new PostgresException("refused $1, $2, $3 and a$1", "ERROR", "ERROR", state, detail: "detail", hint: "hint", position: position, where: where),
            ["Id", "Name"]));

    [TestMethod]
    public void TheConstraintAndTheColumn_AreTold()
    {
        Assert.AreEqual("23505 release_version_key", Provider.Reason(
            new PostgresException("Key (version)=(1.0)", "ERROR", "ERROR", "23505", constraintName: "release_version_key"), []));
        Assert.AreEqual("23502 version", Provider.Reason(
            new PostgresException("null value (1.0)", "ERROR", "ERROR", "23502", columnName: "version"), []));
        Assert.IsNull(Provider.Reason(new NpgsqlException("read"), []));
    }

    private static JsonNode? Node(string typeName, object value)
    {
        var converter = Provider.Reads(typeName, value.GetType());
        Assert.IsNotNull(converter, $"{typeName} is read");
        return converter(value);
    }

    private static T Value<T>(string typeName, object value)
    {
        var converted = Node(typeName, value) as JsonValue;
        Assert.IsNotNull(converted, $"{typeName} is a value");
        Assert.IsTrue(converted.TryGetValue<T>(out var leaf), $"{typeName} is a {typeof(T).Name}");
        return leaf;
    }

    [TestMethod]
    public void AColumn_IsReadAsAValueOfItsType()
    {
        Assert.IsTrue(Value<bool>("boolean", true));
        Assert.AreEqual((short)7, Value<short>("smallint", (short)7));
        Assert.AreEqual(7, Value<int>("integer", 7));
        Assert.AreEqual(long.MaxValue, Value<long>("bigint", long.MaxValue));
        Assert.AreEqual(1.5f, Value<float>("real", 1.5f));
        Assert.AreEqual(1.5d, Value<double>("double precision", 1.5d));
        Assert.AreEqual(1.50m, Value<decimal>("numeric(10,2)", 1.50m));
        Assert.AreEqual("a", Value<string>("text", "a"));
        var id = new Guid("0f8fad5b-d9cb-469f-a165-70867728950e");
        Assert.AreEqual(id, Value<Guid>("uuid", id));
        CollectionAssert.AreEqual(new byte[] { 1, 2 }, Value<byte[]>("bytea", new byte[] { 1, 2 }));
        var at = new DateTime(2026, 12, 23, 9, 30, 0, DateTimeKind.Utc);
        Assert.AreEqual(at, Value<DateTime>("timestamp with time zone", at));
        Assert.AreEqual(new DateTime(2026, 12, 23), Value<DateTime>("date", new DateOnly(2026, 12, 23)));
        Assert.AreEqual(DateTime.MaxValue.Date, Value<DateTime>("date", DateOnly.MaxValue));
        Assert.AreEqual(new TimeSpan(9, 30, 15), Value<TimeSpan>("time without time zone", new TimeOnly(9, 30, 15)));
    }

    [TestMethod]
    [DataRow("json", "null", null, DisplayName = "null")]
    [DataRow("json", "\"x\"", "\"x\"", DisplayName = "a string")]
    [DataRow("jsonb", "12", "12", DisplayName = "a number")]
    [DataRow("jsonb", "true", "true", DisplayName = "a Boolean")]
    [DataRow("jsonb", "{\"a\": [1, null]}", "{\"a\":[1,null]}", DisplayName = "an object and an array")]
    [DataRow("json", "{\"a\": 1, \"A\": 2}", "{\"a\":1,\"A\":2}", DisplayName = "keys that differ by case")]
    [DataRow("json", "[9007199254740993, 0.1234567890123456789, 1e400]", "[9007199254740993,0.1234567890123456789,1e400]",
        DisplayName = "numbers keep their text")]
    public void AJsonColumn_IsReadAsItsValue(string typeName, string text, string? read)
        => Assert.AreEqual(read, Node(typeName, text)?.ToJsonString());

    [TestMethod]
    public void ATextColumnThatLooksLikeJson_IsReadAsText() => Assert.AreEqual("[1, 2]", Value<string>("text", "[1, 2]"));

    [TestMethod]
    public void AJsonColumnThatIsNotJson_Throws()
        => Assert.IsInstanceOfType<JsonException>(Assert.Throws<Exception>(() => Node("json", "{oops")));

    [TestMethod]
    public void AnInfiniteTimestamp_Overflows()
        => Assert.ThrowsExactly<OverflowException>(() => Node("timestamp without time zone", DateTime.MaxValue));

    [TestMethod]
    public void AFunctionThatReturnsNothing_IsReadAsNull() => Assert.IsNull(Node("void", string.Empty));

    [TestMethod]
    [DataRow("interval", typeof(TimeSpan))]
    [DataRow("time with time zone", typeof(DateTimeOffset))]
    [DataRow("integer[]", typeof(Array))]
    [DataRow("int4range", typeof(NpgsqlTypes.NpgsqlRange<int>))]
    [DataRow("inet", typeof(IPAddress))]
    [DataRow("cidr", typeof(IPNetwork))]
    [DataRow("macaddr", typeof(PhysicalAddress))]
    [DataRow("bit varying", typeof(BitArray))]
    [DataRow("point", typeof(NpgsqlTypes.NpgsqlPoint))]
    [DataRow("numeric", typeof(BigInteger))]
    public void AColumnOfAnyOtherType_IsNotRead(string typeName, Type type) => Assert.IsNull(Provider.Reads(typeName, type));
}
