using Npgsql;
using System.Globalization;

namespace RDCore.Web.Tests.Runtime.Data;

// a schema of its own on the PostgreSQL server that RDWEB_TEST_POSTGRESQL names, for one test class: made with the class's tables, and dropped at its end.
// What it asks the server goes through connections of its own, apart from the library's. A connection string gives a user, a host and a password, and so
// can the client's exceptions: a failure to connect is told by its SQLSTATE or its type alone.
internal sealed class PostgreSqlSchema : IAsyncDisposable
{
    public const string Variable = "RDWEB_TEST_POSTGRESQL";

    // how often the server is asked whether a command still runs, and how many times at most: half a minute, a limit that only a failure reaches.
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(100);
    private const int Attempts = 300;

    private readonly NpgsqlDataSource _source;
    private readonly string _name;

    private PostgreSqlSchema(NpgsqlDataSource source, string name)
    {
        _source = source;
        _name = name;
    }

    public static async Task<PostgreSqlSchema> CreateAsync(string script, CancellationToken token)
    {
        if (Environment.GetEnvironmentVariable(Variable) is not { Length: > 0 })
        {
            Assert.Fail($"The tests of the category Database need a PostgreSQL server: set the environment variable {Variable} to a connection string "
                + "whose user may create a schema and an extension.");
        }

        var name = $"rdweb_test_{Guid.NewGuid():N}";
        var schema = new PostgreSqlSchema(NpgsqlDataSource.Create(ConnectionStringOf(name, settings => settings.ApplicationName = "RDWeb.Tests")), name);
        try
        {
            await schema.ExecuteAsync($"CREATE SCHEMA {name}", token);
            await schema.ExecuteAsync(script, token);
            return schema;
        }
        catch
        {
            await schema.DisposeAsync();
            throw;
        }
    }

    // the connection string of the library's database: the server's, its unqualified names the schema's, and its application name the schema's own, by
    // which IsRunningAsync finds the library's commands.
    public string ConnectionString(Action<NpgsqlConnectionStringBuilder>? change = null)
        => ConnectionStringOf(_name, settings =>
        {
            settings.ApplicationName = _name;
            change?.Invoke(settings);
        });

    private static string ConnectionStringOf(string schema, Action<NpgsqlConnectionStringBuilder> change)
    {
        try
        {
            var settings = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(Variable)) { SearchPath = $"{schema},public" };
            change(settings);
            return settings.ConnectionString;
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            throw new AssertFailedException($"The value of the environment variable {Variable} is not a PostgreSQL connection string.");
        }
    }

    public string Name => _name;

    public async Task<NpgsqlConnection> OpenAsync(CancellationToken token)
    {
        try
        {
            return await _source.OpenConnectionAsync(token);
        }
        catch (NpgsqlException exception)
        {
            throw new AssertFailedException(
                $"The server that the environment variable {Variable} names cannot be reached: {exception.SqlState ?? exception.GetType().Name}.");
        }
    }

    public async Task ExecuteAsync(string sql, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(token);
    }

    // the first column of the first row, as text.
    public async Task<string?> ScalarAsync(string sql, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToString(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture);
    }

    // whether the server came to run a command of the library's, or came to run none, before the limit.
    public async Task<bool> IsRunningAsync(bool expected, CancellationToken token)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var running = await ScalarAsync(
                $"SELECT count(*) FROM pg_stat_activity WHERE application_name = '{_name}' AND state = 'active'", token) != "0";
            if (running == expected)
            {
                return running;
            }

            await Task.Delay(Between, token);
        }

        return !expected;
    }

    // whether that many commands under the application name came to wait for a lock at the same time, before the limit.
    public async Task<bool> AreWaitingAsync(string application, int count, CancellationToken token)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (await ScalarAsync($"SELECT count(*) FROM pg_stat_activity WHERE application_name = '{application}' AND wait_event_type = 'Lock'", token)
                == $"{count}")
            {
                return true;
            }

            await Task.Delay(Between, token);
        }

        return false;
    }

    // ends every connection under the application name, as a restart of the server does, and waits until the server has: how many there were, as text.
    public Task<string?> EndConnectionsAsync(string application, CancellationToken token)
        => ScalarAsync("SELECT count(*) FILTER (WHERE ended) FROM "
            + $"(SELECT pg_terminate_backend(pid, 10000) AS ended FROM pg_stat_activity WHERE application_name = '{application}') AS connections", token);

    public async ValueTask DisposeAsync()
    {
        try
        {
            await ExecuteAsync($"DROP SCHEMA IF EXISTS {_name} CASCADE", CancellationToken.None);
        }
        finally
        {
            await _source.DisposeAsync();
        }
    }
}
