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

    // the one way out of a command: unless its rows were all read, whatever ended the reading (an outcome or an exception), it is cancelled before its reader
    // closes, since closing alone would read the rest, past MaxRows and deaf to the run's cancellation.
    private async Task<RDWebDataOutcome> ReadAsync(DbCommand command, CancellationToken run)
    {
        using var reader = await command.ExecuteReaderAsync(run).ConfigureAwait(false);
        var outcome = default(RDWebDataOutcome);
        try
        {
            outcome = await ReadRowsAsync(reader, run).ConfigureAwait(false);
            return outcome;
        }
        finally
        {
            if (outcome.Rows is null)
            {
                command.Cancel();
                try
                {
                    await reader.CloseAsync().ConfigureAwait(false);
                }
                catch (DbException)
                {
                    // the server's report of the cancellation: how the command ended is already known.
                }
            }
        }
    }

    private async Task<RDWebDataOutcome> ReadRowsAsync(DbDataReader reader, CancellationToken run)
    {
        var columns = new string[reader.FieldCount];
        var converters = new Func<object, JsonNode?>[columns.Length];
        for (var i = 0; i < columns.Length; i++)
        {
            columns[i] = reader.GetName(i);
            var type = reader.GetDataTypeName(i);
            if (ConverterOf(reader, i, type) is not { } converter)
            {
                return RDWebDataOutcome.Unreadable(TypeMismatch, $"the column '{columns[i]}' is of type {type}, which isn't read");
            }

            converters[i] = converter;
        }

        var rows = new List<JsonNode?[]>();
        while (await reader.ReadAsync(run).ConfigureAwait(false))
        {
            if (rows.Count == maxRows)
            {
                return RDWebDataOutcome.Failed(DataError.dataTooManyRows, $"{name}: more than {maxRows} rows");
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
                    || (exception is InvalidCastException or ArgumentOutOfRangeException && HasARange(reader.GetDataTypeName(i))))
                {
                    return RDWebDataOutcome.Unreadable(Overflow, $"a value of the column '{columns[i]}' is out of range");
                }
            }

            rows.Add(row);
        }

        // the error of a later statement shows only when its result is reached.
        while (await reader.NextResultAsync(run).ConfigureAwait(false))
        {
            if (reader.FieldCount > 0)
            {
                return RDWebDataOutcome.Failed(DataError.dataCommandFailed, $"{name}: the command returned a second result set");
            }
        }

        await reader.CloseAsync().ConfigureAwait(false);
        return RDWebDataOutcome.Read(new RDWebRows(columns, rows, Math.Max(0, reader.RecordsAffected)));
    }

    // the conversion of a column: null for a type the provider doesn't read, and for one the client has no type for at all, which it refuses to name.
    private Func<object, JsonNode?>? ConverterOf(DbDataReader reader, int column, string type)
    {
        try
        {
            return provider.Reads(type, reader.GetFieldType(column));
        }
        catch (InvalidCastException)
        {
            return null;
        }
    }

    // the types whose values the client can fail to give for being out of .NET's range.
    private static bool HasARange(string type)
        => type == "date" || type.StartsWith("timestamp", StringComparison.Ordinal) || type.StartsWith("numeric", StringComparison.Ordinal);
}
