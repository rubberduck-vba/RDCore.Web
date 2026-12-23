using Microsoft.Extensions.Logging;
using System.Data.Common;
using System.Text.Json.Nodes;

namespace RDCore.Web.Runtime.Data;

// how Execute ended: the rows; a failed command (a DataError, with what the library knows of it); a refusal of the library's own, of the call before it
// connects or of a column (a VBA error number, with what is wrong); or the run's cancellation, which is a break.
internal readonly record struct RDWebDataOutcome(RDWebRows? Rows, DataError? Error, string Verbose, int Number, string Detail, bool IsCancelled)
{
    public static RDWebDataOutcome Read(RDWebRows rows) => new(rows, null, string.Empty, 0, string.Empty, false);

    public static RDWebDataOutcome Failed(DataError error, string verbose) => new(null, error, verbose, 0, string.Empty, false);

    public static RDWebDataOutcome Refused(int number, string detail) => new(null, null, string.Empty, number, detail, false);

    public static RDWebDataOutcome Cancelled { get; } = new(null, null, string.Empty, 0, string.Empty, true);
}

// one database of the configuration. Execute opens a connection, runs the command, reads every row and closes: nothing stays open after it returns, and no
// exception but OutOfMemoryException leaves it.
internal sealed class RDWebDatabase(string name, RDWebDataProvider provider, Lazy<DbDataSource> source, int maxRows, ILogger? logger)
{
    private const int InvalidCall = 5;
    private const int Overflow = 6;
    private const int TypeMismatch = 13;
    private const int NotOptional = 449;
    private const int DuplicateKey = 457;

    public string Name => name;

    public string Provider => provider.Name;

    // parameters is an object whose members are the values of the names the SQL uses, or null for none: a call that can't be sent whole and for certain is
    // refused before a connection is opened.
    public RDWebDataOutcome Execute(string sql, JsonNode? parameters, CancellationToken run)
    {
        var text = provider.Text(sql);
        if (ParametersOf(text, parameters, out var values) is { } refused)
        {
            return refused;
        }

        // the machine waits for its command: the one place that blocks. Nothing here awaits a synchronization context, so the wait cannot deadlock.
#pragma warning disable VSTHRD002
        return ExecuteAsync(text, values, run).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
    }

    // the values of the names the text uses, in the order of their numbers, or the refusal. A member the text doesn't name is ignored. A refusal of a
    // parameter names it as the text does, and no refusal gives a value or a key of the object.
    private RDWebDataOutcome? ParametersOf(RDWebSqlText text, JsonNode? parameters, out DbParameter[] values)
    {
        values = new DbParameter[text.Names.Count];
        if (text.Wrong is { } wrong)
        {
            return RDWebDataOutcome.Refused(InvalidCall, $"the SQL {wrong}");
        }

        if (parameters is not (null or JsonObject))
        {
            return RDWebDataOutcome.Refused(TypeMismatch, "the parameters are an object, whose members or keys are the names the SQL uses");
        }

        for (var i = 0; i < values.Length; i++)
        {
            var name = text.Names[i];
            var members = (parameters as JsonObject)?.Where(member => string.Equals(member.Key, name, StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];
            if (members.Length != 1)
            {
                return members.Length == 0
                    ? RDWebDataOutcome.Refused(NotOptional, $"the parameter '@{name}' has no value")
                    : RDWebDataOutcome.Refused(DuplicateKey, $"the parameter '@{name}' has more than one value: names that differ only by case are the same");
            }

            object? value = null;
            var isValue = members[0].Value is not { } node || (node is JsonValue leaf && leaf.TryGetValue<object>(out value));
            if (!isValue || provider.Parameter(value) is not { } parameter)
            {
                return RDWebDataOutcome.Refused(TypeMismatch,
                    $"the parameter '@{name}' is an object or an array: for a json column, give its text, from JsonValue.Serialize");
            }

            if (value is string given && RDWebSqlText.IsUnsendable(given))
            {
                return RDWebDataOutcome.Failed(DataError.dataInvalidValue,
                    $"{Name}: the parameter '@{name}' has a character that can't be sent: a null character, or half of a surrogate pair");
            }

            values[i] = parameter;
        }

        return null;
    }

    private async Task<RDWebDataOutcome> ExecuteAsync(RDWebSqlText text, DbParameter[] values, CancellationToken run)
    {
        var opening = true;
        try
        {
            using var connection = await source.Value.OpenConnectionAsync(run).ConfigureAwait(false);
            opening = false;
            using var command = connection.CreateCommand();
            command.CommandText = text.Text;
            foreach (var value in values)
            {
                command.Parameters.Add(value);
            }

            return await ReadAsync(command, run).ConfigureAwait(false);
        }
        catch (Exception exception) when (run.IsCancellationRequested && (exception is OperationCanceledException or DbException))
        {
            return RDWebDataOutcome.Cancelled;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            var error = opening ? DataError.dataUnavailable : provider.ErrorOf(exception);
            var verbose = VerboseOf(error, exception, text.Names);
            if (error == DataError.dataUnavailable)
            {
                logger?.LogWarning("The database '{Database}' can't be reached: {Reason}", name, verbose);
            }

            return RDWebDataOutcome.Failed(error, verbose);
        }
    }

    // the database's name, then the SQLSTATE or the exception's type, and for a command the server refused, what the provider may tell of it. A server that
    // can't be reached names users and hosts in its messages, and so does any other exception: none of their text is given.
    private string VerboseOf(DataError error, Exception exception, IReadOnlyList<string> names)
    {
        if (error == DataError.dataUnavailable && exception is DbException { SqlState: { } state })
        {
            return $"{name}: {state}";
        }

        if (provider.Reason(exception, names) is { } reason)
        {
            return $"{name}: {reason}";
        }

        var cause = exception.InnerException is { } inner ? $" ({inner.GetType().Name})" : string.Empty;
        return $"{name}: {exception.GetType().Name}{cause}";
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
                return RDWebDataOutcome.Refused(TypeMismatch, $"the column '{columns[i]}' is of type {type}, which isn't read");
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
                    return RDWebDataOutcome.Refused(Overflow, $"a value of the column '{columns[i]}' is out of range");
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
