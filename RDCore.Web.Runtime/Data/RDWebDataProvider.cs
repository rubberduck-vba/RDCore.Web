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
            _ => DataError.dataCommandFailed,
        },
        { InnerException: TimeoutException } or TimeoutException => DataError.dataTimeout,
        { InnerException: IOException or SocketException } => DataError.dataUnavailable,
        _ => DataError.dataCommandFailed,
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
