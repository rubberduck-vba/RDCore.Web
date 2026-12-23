using Npgsql;
using System.Data.Common;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace RDCore.Web.Runtime.Data;

// what differs from one database server to another. Settings gives the connection string with the settings the library forces, or null for one the
// server's client refuses. Open makes the data source of a database, by its connection string and its name, and connects to nothing. ErrorOf is the
// DataError of an exception a command raised. Reads gives the conversion of a column, by its data type name and field type, to the value of a row, or null
// for a column that is not read.
internal sealed record RDWebDataProvider(
    string Name,
    Func<string, string?> Settings,
    Func<string, string, DbDataSource> Open,
    Func<Exception, DataError> ErrorOf,
    Func<string, Type, Func<object, JsonNode?>?> Reads)
{
    public static RDWebDataProvider PostgreSql { get; } = new("PostgreSQL", PostgreSqlSettings, PostgreSqlOpen, PostgreSqlErrorOf, PostgreSqlReads);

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
            };
            if (string.IsNullOrEmpty(settings.ApplicationName))
            {
                settings.ApplicationName = "RDWeb";
            }

            return settings.ConnectionString;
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
            _ => DataError.dataCommandFailed,
        },
        { InnerException: TimeoutException } or TimeoutException => DataError.dataTimeout,
        { InnerException: IOException or SocketException } => DataError.dataUnavailable,
        _ => DataError.dataCommandFailed,
    };

    private static Func<object, JsonNode?>? PostgreSqlReads(string typeName, Type type)
    {
        // a function that returns nothing, such as pg_sleep.
        if (typeName == "void")
        {
            return _ => null;
        }

        if (type == typeof(string))
        {
            // a json column is read as its value; return JsonValue.Create here to read it as its text.
            return typeName is "json" or "jsonb" ? value => JsonNode.Parse((string)value) : value => JsonValue.Create((string)value);
        }

        if (type == typeof(bool))
        {
            return value => JsonValue.Create((bool)value);
        }

        if (type == typeof(short))
        {
            return value => JsonValue.Create((short)value);
        }

        if (type == typeof(int))
        {
            return value => JsonValue.Create((int)value);
        }

        if (type == typeof(long))
        {
            return value => JsonValue.Create((long)value);
        }

        if (type == typeof(float))
        {
            return value => JsonValue.Create((float)value);
        }

        if (type == typeof(double))
        {
            return value => JsonValue.Create((double)value);
        }

        if (type == typeof(decimal))
        {
            return value => JsonValue.Create((decimal)value);
        }

        if (type == typeof(Guid))
        {
            return value => JsonValue.Create((Guid)value);
        }

        if (type == typeof(byte[]))
        {
            return value => JsonValue.Create<byte[]>((byte[])value);
        }

        if (type == typeof(DateTime))
        {
            // DateTime.MaxValue is how infinity is read.
            return value => (DateTime)value == DateTime.MaxValue ? throw new OverflowException() : JsonValue.Create((DateTime)value);
        }

        if (type == typeof(DateOnly))
        {
            return value => JsonValue.Create(((DateOnly)value).ToDateTime(TimeOnly.MinValue));
        }

        if (type == typeof(TimeOnly))
        {
            return value => JsonValue.Create<TimeSpan>(((TimeOnly)value).ToTimeSpan());
        }

        return null;
    }
}
