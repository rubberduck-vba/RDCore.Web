using Microsoft.Extensions.Logging;
using Npgsql;
using System.Data.Common;
using System.Text.Json.Nodes;

namespace RDCore.Web.Runtime.Data;

// how Execute ended: the rows; a failed command (a DataError, with what the library knows of it); a column that cannot be read (a VBA error number, with
// what is wrong); or the run's cancellation, which is a break.
internal readonly record struct RDWebDataOutcome(RDWebRows? Rows, DataError? Error, string Verbose, int Number, string Detail, bool IsCancelled)
{
    public static RDWebDataOutcome Read(RDWebRows rows) => new(rows, null, string.Empty, 0, string.Empty, false);

    public static RDWebDataOutcome Failed(DataError error, string verbose) => new(null, error, verbose, 0, string.Empty, false);

    public static RDWebDataOutcome Unreadable(int number, string detail) => new(null, null, string.Empty, number, detail, false);

    public static RDWebDataOutcome Cancelled { get; } = new(null, null, string.Empty, 0, string.Empty, true);
}

// one database of the configuration. Execute opens a connection, runs the command, reads every row and closes: nothing stays open after it returns, and no
// exception but OutOfMemoryException leaves it.
internal sealed class RDWebDatabase(string name, RDWebDataProvider provider, Lazy<DbDataSource> source, int maxRows, ILogger? logger)
{
    private const int Overflow = 6;
    private const int TypeMismatch = 13;

    public string Name => name;

    public string Provider => provider.Name;

    // the machine waits for its command: the one place that blocks. Nothing here awaits a synchronization context, so the wait cannot deadlock.
#pragma warning disable VSTHRD002
    public RDWebDataOutcome Execute(string sql, CancellationToken run) => ExecuteAsync(sql, run).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002

    private async Task<RDWebDataOutcome> ExecuteAsync(string sql, CancellationToken run)
    {
        var opening = true;
        try
        {
            using var connection = await source.Value.OpenConnectionAsync(run).ConfigureAwait(false);
            opening = false;
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return await ReadAsync(command, run).ConfigureAwait(false);
        }
        catch (Exception exception) when (run.IsCancellationRequested && (exception is OperationCanceledException or DbException))
        {
            return RDWebDataOutcome.Cancelled;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            var error = opening ? DataError.dataUnavailable : provider.ErrorOf(exception);
            var verbose = VerboseOf(error, exception);
            if (error == DataError.dataUnavailable)
            {
                logger?.LogWarning("The database '{Database}' can't be reached: {Reason}", name, verbose);
            }

            return RDWebDataOutcome.Failed(error, verbose);
        }
    }

    // the database's name, the SQLSTATE or the exception's type, and for a command the server refused, its constraint and primary message. A server that
    // can't be reached names users and hosts in its messages, and so does any other exception: none of their text is given.
    private string VerboseOf(DataError error, Exception exception)
    {
        if (exception is not PostgresException server)
        {
            var cause = exception.InnerException is { } inner ? $" ({inner.GetType().Name})" : string.Empty;
            return $"{name}: {exception.GetType().Name}{cause}";
        }

        if (error == DataError.dataUnavailable)
        {
            return $"{name}: {server.SqlState}";
        }

        var constraint = server.ConstraintName is { } violated ? $" {violated}" : string.Empty;
        return $"{name}: {server.SqlState}{constraint}: {server.MessageText}";
    }

    private async Task<RDWebDataOutcome> ReadAsync(DbCommand command, CancellationToken run)
    {
        using var reader = await command.ExecuteReaderAsync(run).ConfigureAwait(false);
        var columns = new string[reader.FieldCount];
        var converters = new Func<object, JsonNode?>[columns.Length];
        for (var i = 0; i < columns.Length; i++)
        {
            columns[i] = reader.GetName(i);
            var type = reader.GetDataTypeName(i);
            if (provider.Reads(type, reader.GetFieldType(i)) is not { } converter)
            {
                return Stop(command, reader, RDWebDataOutcome.Unreadable(TypeMismatch, $"the column '{columns[i]}' is of type {type}, which isn't read"));
            }

            converters[i] = converter;
        }

        var rows = new List<JsonNode?[]>();
        while (await reader.ReadAsync(run).ConfigureAwait(false))
        {
            if (rows.Count == maxRows)
            {
                return Stop(command, reader, RDWebDataOutcome.Failed(DataError.dataTooManyRows, $"{name}: more than {maxRows} rows"));
            }

            var row = new JsonNode?[columns.Length];
            for (var i = 0; i < columns.Length; i++)
            {
                try
                {
                    var value = reader.GetValue(i);
                    row[i] = value is DBNull ? null : converters[i](value);
                }
                catch (Exception exception) when (exception is OverflowException
                    || (exception is InvalidCastException && reader.GetDataTypeName(i).StartsWith("numeric", StringComparison.Ordinal)))
                {
                    return Stop(command, reader, RDWebDataOutcome.Unreadable(Overflow, $"a value of the column '{columns[i]}' is out of range"));
                }
            }

            rows.Add(row);
        }

        // the error of a later statement shows only when its result is reached.
        while (await reader.NextResultAsync(run).ConfigureAwait(false))
        {
            if (reader.FieldCount > 0)
            {
                return Stop(command, reader, RDWebDataOutcome.Failed(DataError.dataCommandFailed, $"{name}: the command returned a second result set"));
            }
        }

        await reader.CloseAsync().ConfigureAwait(false);
        return RDWebDataOutcome.Read(new RDWebRows(columns, rows, Math.Max(0, reader.RecordsAffected)));
    }

    // gives up on a command before its end: cancelled first, since closing its reader would read the rest.
    private static RDWebDataOutcome Stop(DbCommand command, DbDataReader reader, RDWebDataOutcome outcome)
    {
        command.Cancel();
        try
        {
            reader.Close();
        }
        catch (DbException)
        {
            // the server's report of the cancellation: the outcome is already known.
        }

        return outcome;
    }
}
