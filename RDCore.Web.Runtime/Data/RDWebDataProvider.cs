using Npgsql;
using NpgsqlTypes;
using System.Data.Common;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RDCore.Web.Runtime.Data;

// what differs from one database server to another. Settings gives the connection string with the settings the library forces, or null for one the
// server's client refuses. Open makes the data source of a database, by its connection string and its name, and connects to nothing. ErrorOf is the
// DataError of an exception a command raised. Reads gives the conversion of a column, by its data type name and field type, to the value of a row, or null
// for a column that is not read. Text reads the names a command's SQL uses. Parameter makes the unnamed parameter of a .NET value, null being NULL, or gives
// null for a value of a type that isn't sent. Reason is what may be told of a server's error, given the names of the command's parameters, or null for an
// exception that isn't the server's: no value of a parameter is ever in it.
internal sealed record RDWebDataProvider(
    string Name,
    Func<string, string?> Settings,
    Func<string, string, DbDataSource> Open,
    Func<Exception, DataError> ErrorOf,
    Func<string, Type, Func<object, JsonNode?>?> Reads,
    Func<string, RDWebSqlText> Text,
    Func<object?, DbParameter?> Parameter,
    Func<Exception, IReadOnlyList<string>, string?> Reason)
{
    public static RDWebDataProvider PostgreSql { get; } = new("PostgreSQL", PostgreSqlSettings, PostgreSqlOpen, PostgreSqlErrorOf, PostgreSqlReads,
        RDWebSqlText.PostgreSql, PostgreSqlParameter, PostgreSqlReason);

    public static IReadOnlyDictionary<string, RDWebDataProvider> ByName { get; }
        = new[] { PostgreSql }.ToDictionary(provider => provider.Name, StringComparer.OrdinalIgnoreCase);

    private static string? PostgreSqlSettings(string connectionString)
    {
        try
        {
            var settings = new NpgsqlConnectionStringBuilder(connectionString)
            {
                Timezone = "UTC",
                IncludeErrorDetail = false,
                LogParameters = false,
                PersistSecurityInfo = false,
                Enlist = false,
                // the names are read in the text the server receives: in another encoding, a byte of it could be another character.
                ClientEncoding = "UTF8",
                Encoding = "UTF8",
            };
            if (string.IsNullOrEmpty(settings.ApplicationName))
            {
                settings.ApplicationName = "RDWeb";
            }

            // the client has no default host, and refuses to make a data source without one.
            return string.IsNullOrWhiteSpace(settings.Host) ? null : settings.ConnectionString;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // the exception's text can quote the connection string: none of it is kept.
            return null;
        }
    }

    // named, so that no connection string becomes a metric's label.
    private static DbDataSource PostgreSqlOpen(string connectionString, string name)
        => new NpgsqlDataSourceBuilder(connectionString) { Name = $"RDWeb.{name}" }.Build();

    private static DataError PostgreSqlErrorOf(Exception exception) => exception switch
    {
        PostgresException { SqlState: var state } => state switch
        {
            "57P01" or "57P02" or "57P03" => DataError.dataUnavailable,
            _ when state.StartsWith("08", StringComparison.Ordinal) => DataError.dataUnavailable,
            "57014" or "55P03" => DataError.dataTimeout,
            "23505" => DataError.dataUniqueViolation,
            "23503" => DataError.dataForeignKeyViolation,
            "23514" or "23502" or "23P01" => DataError.dataConstraintViolation,
            "40001" or "40P01" => DataError.dataConflict,
            "22P02" or "22007" or "22008" or "22003" or "22001" or "22021" or "22P05" or "2201W" or "2201X" => DataError.dataInvalidValue,
            _ => DataError.dataCommandFailed,
        },
        { InnerException: TimeoutException } or TimeoutException => DataError.dataTimeout,
        { InnerException: IOException or SocketException } => DataError.dataUnavailable,
        _ => DataError.dataCommandFailed,
    };

    // PostgreSQL's names for the errors a command's text or values most often cause.
    private static readonly Dictionary<string, string> PostgreSqlConditions = new()
    {
        ["22001"] = "string_data_right_truncation",
        ["22003"] = "numeric_value_out_of_range",
        ["22007"] = "invalid_datetime_format",
        ["22008"] = "datetime_field_overflow",
        ["2201W"] = "invalid_row_count_in_limit_clause",
        ["2201X"] = "invalid_row_count_in_result_offset_clause",
        ["22021"] = "character_not_in_repertoire",
        ["22P02"] = "invalid_text_representation",
        ["22P05"] = "untranslatable_character",
        ["42501"] = "insufficient_privilege",
        ["42601"] = "syntax_error",
        ["42P10"] = "invalid_column_reference",
    };

    // the SQLSTATE, its name for those listed above, and the constraint and the column the server gives. Its message is kept only for a mistake it found by
    // reading the text, before it had any value: class 42, at a position of the text or for a parameter with no type (42P18), and outside any function. Class
    // 42 alone isn't enough: a function given a value can quote it in such an error, as to_tsquery and nextval do.
    private static string? PostgreSqlReason(Exception exception, IReadOnlyList<string> names)
    {
        if (exception is not PostgresException server)
        {
            return null;
        }

        var state = server.SqlState;
        var reason = string.Join(' ', new[] { state, PostgreSqlConditions.GetValueOrDefault(state), server.ConstraintName, server.ColumnName }
            .Where(part => !string.IsNullOrEmpty(part)));
        var isOfTheText = state.StartsWith("42", StringComparison.Ordinal) && (server.Position > 0 || state == "42P18")
            && string.IsNullOrEmpty(server.Where);
        return isOfTheText ? $"{reason}: {WithNames(server.MessageText, names)}" : reason;
    }

    // the server knows a parameter by its number: $1 is written back as the name the text has.
    private static string WithNames(string message, IReadOnlyList<string> names)
        => Regex.Replace(message, @"(?<![\w$])\$([0-9]+)", match
            => int.TryParse(match.Groups[1].ValueSpan, out var number) && number > 0 && number <= names.Count ? $"@{names[number - 1]}" : match.Value);

    // the parameter of a value: a text has no type of its own, so that the server reads it as it reads a quoted literal, and neither has NULL. A date's
    // digits are UTC's, which is the session's time zone.
    private static DbParameter? PostgreSqlParameter(object? value) => value switch
    {
        null => new NpgsqlParameter { Value = DBNull.Value },
        string => new NpgsqlParameter { Value = value, NpgsqlDbType = NpgsqlDbType.Unknown },
        bool => new NpgsqlParameter { Value = value, NpgsqlDbType = NpgsqlDbType.Boolean },
        byte number => new NpgsqlParameter { Value = (short)number, NpgsqlDbType = NpgsqlDbType.Smallint },
        short => new NpgsqlParameter { Value = value, NpgsqlDbType = NpgsqlDbType.Smallint },
        int => new NpgsqlParameter { Value = value, NpgsqlDbType = NpgsqlDbType.Integer },
        long => new NpgsqlParameter { Value = value, NpgsqlDbType = NpgsqlDbType.Bigint },
        decimal => new NpgsqlParameter { Value = value, NpgsqlDbType = NpgsqlDbType.Numeric },
        float => new NpgsqlParameter { Value = value, NpgsqlDbType = NpgsqlDbType.Real },
        double => new NpgsqlParameter { Value = value, NpgsqlDbType = NpgsqlDbType.Double },
        DateTime at => new NpgsqlParameter { Value = DateTime.SpecifyKind(at, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz },
        byte[] => new NpgsqlParameter { Value = value, NpgsqlDbType = NpgsqlDbType.Bytea },
        _ => null,
    };

    // the columns read by their field type; a column of any other one is not read.
    private static readonly Dictionary<Type, Func<object, JsonNode?>> PostgreSqlTypes = new()
    {
        [typeof(string)] = value => JsonValue.Create((string)value),
        [typeof(bool)] = value => JsonValue.Create((bool)value),
        [typeof(short)] = value => JsonValue.Create((short)value),
        [typeof(int)] = value => JsonValue.Create((int)value),
        [typeof(long)] = value => JsonValue.Create((long)value),
        [typeof(float)] = value => JsonValue.Create((float)value),
        [typeof(double)] = value => JsonValue.Create((double)value),
        [typeof(decimal)] = value => JsonValue.Create((decimal)value),
        [typeof(Guid)] = value => JsonValue.Create((Guid)value),
        [typeof(byte[])] = value => JsonValue.Create<byte[]>((byte[])value),
        // DateTime.MaxValue is how infinity is read.
        [typeof(DateTime)] = value => (DateTime)value == DateTime.MaxValue ? throw new OverflowException() : JsonValue.Create((DateTime)value),
        [typeof(DateOnly)] = value => JsonValue.Create(((DateOnly)value).ToDateTime(TimeOnly.MinValue)),
        [typeof(TimeOnly)] = value => JsonValue.Create<TimeSpan>(((TimeOnly)value).ToTimeSpan()),
    };

    private static Func<object, JsonNode?>? PostgreSqlReads(string typeName, Type type) => typeName switch
    {
        // a function that returns nothing, such as pg_sleep.
        "void" => _ => null,
        // a json column is read as its value; without this arm it is read as its text.
        "json" or "jsonb" => value => JsonNode.Parse((string)value),
        _ => PostgreSqlTypes.GetValueOrDefault(type),
    };
}
