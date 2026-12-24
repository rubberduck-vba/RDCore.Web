using Microsoft.Extensions.Logging;
using Npgsql;
using RDCore.Web.Runtime.Data;
using System.Data.Common;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Runtime.Data;

/// <summary>
/// Execute (<see cref="RDWebDatabase"/>), over a database in memory: the rows it reads, how each failure ends, and what it says of it.
/// </summary>
[TestClass]
public sealed class RDWebDatabaseTests
{
    // texts no other has, so that finding one anywhere it should not be is news.
    private const string Password = "pw_Secret7RecognisableZ";
    private const string ConnectionString = $"Host=host_Secret;Username=user_Secret;Password={Password}";

    internal sealed class CapturedLog : ILogger
    {
        public List<(LogLevel Level, string Text)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add((logLevel, $"{formatter(state, exception)} {exception}"));
    }

    private readonly CapturedLog _log = new();

    private static RDWebDatabases Databases(Func<string, string, DbDataSource> open, ILogger? log, int maxRows = 100)
        => new(RDWebDataOptionsTests.Options(("site:Provider", "PostgreSQL"), ("site:ConnectionString", ConnectionString), ("site:MaxRows", $"{maxRows}"),
            ("broken:Provider", "PostgreSQL"), ("broken:ConnectionString", $"Nonsense={Password}")), log, open);

    private RDWebDataOutcome Execute(FakeDataSource source, int maxRows = 100, CancellationToken run = default, string sql = "SELECT 1",
        JsonNode? parameters = null)
    {
        using var databases = Databases((_, _) => source, _log, maxRows);
        var database = databases.Find("site", out var wrong);
        Assert.IsNotNull(database, wrong);
        return database.Execute(sql, parameters, run);
    }

    private static RDWebRows Rows(RDWebDataOutcome outcome)
    {
        Assert.IsNotNull(outcome.Rows, $"rows: {outcome.Error} {outcome.Verbose} {outcome.Number} {outcome.Detail}");
        return outcome.Rows;
    }

    private static FakeResult Numbers(params int[] values)
    {
        var result = new FakeResult(("n", "integer", typeof(int)));
        foreach (var value in values)
        {
            result.With(value);
        }

        return result;
    }

    private static PostgresException Server(string state, string message = "refused", string? constraint = null)
        => new(message, "ERROR", "ERROR", state, detail: $"{Password} detail", hint: $"{Password} hint", where: $"{Password} where",
            constraintName: constraint);

    private static string? Value(RDWebRows rows, int row, string column)
    {
        Assert.IsTrue(rows.TryGet(row, column, out var value), column);
        return value?.ToJsonString();
    }

    [TestMethod]
    public void TheRows_AreReadByColumnNameInAnyCase_TheFirstColumnOfAName()
    {
        var source = new FakeDataSource(new FakeResult(("Id", "integer", typeof(int)), ("note", "text", typeof(string)), ("ID", "integer", typeof(int)))
            .With(1, DBNull.Value, 9)
            .With(2, "b", 8));

        var rows = Rows(Execute(source, sql: "SELECT * FROM t"));

        Assert.AreEqual((2, 0), (rows.Count, rows.Affected));
        Assert.AreEqual("1", Value(rows, 0, "id"));
        Assert.IsNull(Value(rows, 0, "NOTE"));
        Assert.AreEqual("\"b\"", Value(rows, 1, "note"));
        Assert.IsFalse(rows.TryGet(0, "absent", out _));
        Assert.AreEqual("SELECT * FROM t", source.CommandText);
        Assert.AreEqual((1, 1, 0), (source.Opened, source.Closed, source.Cancels));
    }

    [TestMethod]
    public void ACommandThatReturnsNoRows_GivesTheRowsItChanged()
    {
        var rows = Rows(Execute(new FakeDataSource { RecordsAffected = 3 }));

        Assert.AreEqual((0, 3), (rows.Count, rows.Affected));
    }

    [TestMethod]
    public void AnErrorOfALaterStatement_FailsTheCommand()
    {
        var source = new FakeDataSource(Numbers(1)) { Advancing = _ => throw Server("23505", "duplicate key", "release_version_key") };

        var outcome = Execute(source);

        Assert.AreEqual((DataError.dataUniqueViolation, "site: 23505 release_version_key"), (outcome.Error, outcome.Verbose));
        Assert.AreEqual(1, source.Closed);
    }

    [TestMethod]
    public void ASecondResultSet_FailsTheCommand()
    {
        var source = new FakeDataSource(Numbers(1), Numbers(2));

        var outcome = Execute(source);

        Assert.AreEqual((DataError.dataCommandFailed, 1), (outcome.Error, source.Cancels));
    }

    [TestMethod]
    public void MaxRows_IsTheMostACommandReturns_AndTheRestIsNotRead()
    {
        Assert.AreEqual(2, Rows(Execute(new FakeDataSource(Numbers(1, 2)), maxRows: 2)).Count);

        var source = new FakeDataSource(Numbers(1, 2, 3, 4, 5));
        var cancelsAtClose = 0;
        source.Closing = () => cancelsAtClose = source.Cancels;

        var outcome = Execute(source, maxRows: 2);

        Assert.AreEqual((DataError.dataTooManyRows, 3), (outcome.Error, source.RowsRead));
        Assert.AreEqual(1, cancelsAtClose, "the command is cancelled before its reader closes");
    }

    [TestMethod]
    public void WhatClosingACancelledCommandThrows_DoesNotReplaceItsOutcome()
    {
        var source = new FakeDataSource(Numbers(1, 2)) { Closing = () => throw Server("57014") };

        Assert.AreEqual(DataError.dataTooManyRows, Execute(source, maxRows: 1).Error);
    }

    [TestMethod]
    public void AColumnThatIsNotRead_IsError13_BeforeAnyRow()
    {
        var source = new FakeDataSource(new FakeResult(("n", "integer", typeof(int)), ("lasted", "interval", typeof(TimeSpan))).With(1, TimeSpan.Zero));

        var outcome = Execute(source);

        Assert.AreEqual((13, 1, 0), (outcome.Number, source.Cancels, source.RowsRead));
        Assert.Contains("'lasted'", outcome.Detail);
        Assert.Contains("interval", outcome.Detail);
        Assert.IsNull(outcome.Rows);
    }

    [TestMethod]
    public void AColumnOfATypeTheClientDoesNotKnow_IsError13_AndTheRestIsNotRead()
    {
        var source = new FakeDataSource(new FakeResult(("r", "release", typeof(object))) { Unmapped = "release" }.With("x"));

        var outcome = Execute(source);

        Assert.AreEqual((13, 1, 0), (outcome.Number, source.Cancels, source.RowsRead), outcome.Verbose);
        Assert.Contains("'r'", outcome.Detail);
        Assert.Contains("release", outcome.Detail);
    }

    [TestMethod]
    public void AValueThatFails_CancelsTheCommand_BeforeItsReaderCloses()
    {
        var source = new FakeDataSource(new FakeResult(("data", "json", typeof(string))).With("{oops").With("{}"));
        var cancelsAtClose = 0;
        source.Closing = () => cancelsAtClose = source.Cancels;

        Assert.AreEqual(DataError.dataCommandFailed, Execute(source).Error);
        Assert.AreEqual((1, 1), (cancelsAtClose, source.RowsRead));
    }

    [TestMethod]
    public void AValueOutOfRange_IsError6_NamingItsColumn()
    {
        var infinite = new FakeResult(("at", "timestamp with time zone", typeof(DateTime))).With(DateTime.MaxValue);
        var tooLong = new FakeResult(("total", "numeric", typeof(decimal)))
        {
            Thrown = (_, _) => new InvalidCastException(Password),
        }.With(0m);

        var beforeYear1 = new FakeResult(("born", "timestamp with time zone", typeof(DateTime)))
        {
            Thrown = (_, _) => new InvalidCastException("Out of range of DateTime"),
        }.With(DateTime.MinValue);
        var pastYear9999 = new FakeResult(("until", "date", typeof(DateOnly)))
        {
            Thrown = (_, _) => new ArgumentOutOfRangeException(Password),
        }.With(DateOnly.MinValue);

        foreach (var (result, column) in new[] { (infinite, "'at'"), (tooLong, "'total'"), (beforeYear1, "'born'"), (pastYear9999, "'until'") })
        {
            var outcome = Execute(new FakeDataSource(result));

            Assert.AreEqual(6, outcome.Number, column);
            Assert.Contains(column, outcome.Detail);
            Assert.DoesNotContain(Password, outcome.Detail);
        }
    }

    [TestMethod]
    public void AJsonColumnThatIsNotJson_FailsTheCommand()
    {
        var source = new FakeDataSource(new FakeResult(("data", "json", typeof(string))).With($"{{{Password}"));

        var outcome = Execute(source);

        Assert.AreEqual(DataError.dataCommandFailed, outcome.Error);
        Assert.DoesNotContain(Password, outcome.Verbose);
    }

    [TestMethod]
    public void ACommandTimeout_ThatIsNotTheRuns_IsATimeout()
    {
        var source = new FakeDataSource { Running = _ => throw new NpgsqlException("read", new TimeoutException()) };

        var outcome = Execute(source);

        Assert.AreEqual((DataError.dataTimeout, "site: NpgsqlException (TimeoutException)"), (outcome.Error, outcome.Verbose));
    }

    [TestMethod]
    [DataRow("opening")]
    [DataRow("running")]
    [DataRow("reading")]
    public async Task TheRunsCancellation_IsNoError(string phase)
    {
        var source = new FakeDataSource(Numbers(1));
        switch (phase)
        {
            case "opening":
                source.Opening = source.WaitAsync;
                break;
            case "running":
                source.Running = source.WaitAsync;
                break;
            default:
                source.Reading = source.WaitAsync;
                break;
        }

        using var run = new CancellationTokenSource();
        var execution = Task.Run(() => Execute(source, run: run.Token));
        await Task.WhenAny(source.Waiting.Task, execution);
        Assert.IsTrue(source.Waiting.Task.IsCompleted, $"the command waits while {phase}");
        await run.CancelAsync();
        var outcome = await execution;

        Assert.IsTrue(outcome.IsCancelled, $"{outcome.Error} {outcome.Verbose}");
        Assert.AreEqual(source.Opened, source.Closed);
        Assert.IsEmpty(_log.Lines);
    }

    [TestMethod]
    public void TheValues_AreSentByPosition_InTheOrderTheTextFirstUsesTheirNames()
    {
        var source = new FakeDataSource { RecordsAffected = 1 };

        var rows = Rows(Execute(source, sql: "UPDATE release SET notes = @Notes, version = @VERSION WHERE id = @id AND version <> @version",
            parameters: new JsonObject { ["Id"] = 7, ["version"] = "1.0", ["Notes"] = null, ["Unused"] = new JsonObject(), ["OwnerId"] = 9 }));

        Assert.AreEqual(1, rows.Affected);
        Assert.AreEqual("UPDATE release SET notes =  $1, version =  $2 WHERE id =  $3 AND version <>  $2", source.CommandText);
        CollectionAssert.AreEqual(new object[] { DBNull.Value, "1.0", 7 }, source.Parameters.Select(parameter => parameter.Value).ToArray());
        Assert.AreEqual((1, 1), (source.Opened, source.Closed));
    }

    // left in the text, @id is the absolute value of the column: every row with an id of 0 or more would be deleted.
    private const string Delete = "DELETE FROM release WHERE id = @id";

    private void AssertRefused(int number, string sql, JsonNode? parameters)
    {
        var source = new FakeDataSource();

        var outcome = Execute(source, sql: sql, parameters: parameters);

        Assert.AreEqual((number, 0, (string?)null), (outcome.Number, source.Opened, source.CommandText), $"{outcome.Error} {outcome.Detail}");
        Assert.IsNull(outcome.Rows);
        Assert.DoesNotContain("_Secret", outcome.ToString());
        Assert.IsEmpty(_log.Lines);
        if (number != 13 || parameters is JsonObject)
        {
            Assert.Contains("'@id'", outcome.Detail);
        }
    }

    [TestMethod]
    public void ANameWithNoValue_IsError449_AndNothingConnects()
    {
        AssertRefused(449, Delete, null);
        AssertRefused(449, Delete, new JsonObject());
        AssertRefused(449, Delete, new JsonObject { ["ids"] = "value_Secret" });
    }

    [TestMethod]
    public void TwoValuesOfAName_AreError457_AndNothingConnects()
        => AssertRefused(457, Delete, new JsonObject { ["Id"] = "value_Secret", ["ID"] = 2 });

    [TestMethod]
    public void AValueThatIsAnObjectOrAnArray_IsError13_AndNothingConnects()
    {
        AssertRefused(13, Delete, new JsonObject { ["id"] = new JsonObject { ["key_Secret"] = 1 } });
        AssertRefused(13, Delete, new JsonObject { ["id"] = new JsonArray("value_Secret") });
    }

    [TestMethod]
    public void ATextValueThatCannotBeSent_IsAnInvalidValue_AndNothingConnects()
    {
        foreach (var character in new[] { '\0', '\ud800', '\udc00' })
        {
            var source = new FakeDataSource();

            var outcome = Execute(source, sql: Delete, parameters: new JsonObject { ["id"] = $"value_Secret{character}" });

            Assert.AreEqual((DataError.dataInvalidValue, 0), (outcome.Error, source.Opened), $"U+{(int)character:X4}");
            Assert.Contains("'@id'", outcome.Verbose);
            Assert.DoesNotContain("_Secret", outcome.ToString());
        }
    }

    [TestMethod]
    public void ParametersThatAreNotAnObject_AreError13_AndNothingConnects()
    {
        AssertRefused(13, Delete, new JsonArray("value_Secret"));
        AssertRefused(13, "SELECT 1", JsonValue.Create("value_Secret"));
    }

    [TestMethod]
    public void NothingConnects_NorIsADataSourceMade_BeforeExecute()
    {
        var made = 0;
        var source = new FakeDataSource(Numbers(1));
        using var databases = Databases((_, _) =>
        {
            made++;
            return source;
        }, null);

        var database = databases.Find("SITE", out _);

        Assert.AreEqual((0, 0), (made, source.Opened));
        Assert.IsNotNull(database);
        Rows(database.Execute("SELECT 1", null, default));
        Rows(database.Execute("SELECT 1", null, default));
        Assert.AreEqual((1, 2, 2), (made, source.Opened, source.Closed));
    }

    [TestMethod]
    public void AName_ThatIsUnknownOrWronglyConfigured_HasNoDatabase()
    {
        using var databases = Databases((_, _) => new FakeDataSource(), null);

        Assert.IsNull(databases.Find("absent", out var unknown));
        Assert.Contains("'absent'", unknown);
        Assert.IsNull(databases.Find("broken", out var wrong));
        Assert.Contains("RDWeb:Data:broken:ConnectionString", wrong);
        Assert.DoesNotContain(Password, wrong);
    }

    [TestMethod]
    public void NoFailure_GivesAPasswordAUserOrAServer()
    {
        var secrets = new Exception[]
        {
            new NpgsqlException($"Failed to connect to {ConnectionString}", new SocketException()),
            new ArgumentException(ConnectionString),
            Server("28P01", $"password authentication failed for user \"user_Secret\" {Password}"),
        };
        var value = new JsonObject { ["Id"] = "value_Secret" };
        var outcomes = new List<(RDWebDataOutcome Outcome, DataError Error)>();
        foreach (var secret in secrets)
        {
            outcomes.Add((Execute(new FakeDataSource { Opening = _ => throw secret }), DataError.dataUnavailable));
        }

        using (var unopened = Databases((connectionString, _) => throw new ArgumentException(connectionString), _log))
        {
            var database = unopened.Find("site", out _);
            Assert.IsNotNull(database);
            outcomes.Add((database.Execute("SELECT 1", null, default), DataError.dataUnavailable));
        }

        outcomes.Add((Execute(new FakeDataSource { Running = _ => throw new NpgsqlException(ConnectionString, new IOException(ConnectionString)) }),
            DataError.dataUnavailable));
        outcomes.Add((Execute(new FakeDataSource { Running = _ => throw new InvalidOperationException(ConnectionString) }), DataError.dataCommandFailed));
        outcomes.Add((Execute(new FakeDataSource { Running = _ => throw Server("42501") }), DataError.dataCommandFailed));
        outcomes.Add((Execute(new FakeDataSource(Numbers(1)) { Reading = _ => throw Server("57P01") }), DataError.dataUnavailable));
        outcomes.Add((Execute(new FakeDataSource { Running = _ => throw Server("22P02", "invalid input syntax for type integer: \"value_Secret\"") },
            sql: "SELECT @Id::integer", parameters: value), DataError.dataInvalidValue));
        outcomes.Add((Execute(new FakeDataSource { Running = _ => throw Server("42601", "syntax error in tsquery: \"value_Secret\"") },
            sql: "SELECT to_tsquery(@Id)", parameters: value), DataError.dataCommandFailed));

        foreach (var (outcome, error) in outcomes)
        {
            Assert.AreEqual(error, outcome.Error, outcome.Verbose);
            Assert.DoesNotContain("_Secret", outcome.ToString());
        }

        Assert.HasCount(6, _log.Lines, "one warning for each command that could not reach the database");
        foreach (var (level, text) in _log.Lines)
        {
            Assert.AreEqual(LogLevel.Warning, level);
            Assert.Contains("site", text);
            Assert.DoesNotContain("_Secret", text);
        }
    }
}
