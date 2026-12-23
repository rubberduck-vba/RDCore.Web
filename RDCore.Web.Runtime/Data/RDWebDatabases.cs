using Microsoft.Extensions.Logging;
using System.Data.Common;

namespace RDCore.Web.Runtime.Data;

// the databases of one library factory. A database's data source is made at its first use, and disposed with these; nothing connects before Execute.
internal sealed class RDWebDatabases : IDisposable
{
    private readonly Dictionary<string, (RDWebDatabaseOptions Options, RDWebDatabase? Database)> _databases = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Lazy<DbDataSource>> _sources = [];

    public RDWebDatabases(RDWebDataOptions options, ILogger? logger)
        : this(options, logger, null)
    {
    }

    // the tests' data sources, in place of the provider's.
    internal RDWebDatabases(RDWebDataOptions options, ILogger? logger, Func<string, string, DbDataSource>? open)
    {
        foreach (var (name, configured) in options.Databases)
        {
            RDWebDatabase? database = null;
            if (configured is { Wrong: null, Provider: { } provider })
            {
                var source = new Lazy<DbDataSource>(() => (open ?? provider.Open)(configured.ConnectionString, configured.Name));
                _sources.Add(source);
                database = new RDWebDatabase(configured.Name, provider, source, configured.MaxRows, logger);
            }

            _databases[name] = (configured, database);
        }
    }

    // the database of that name, or null and what is wrong.
    public RDWebDatabase? Find(string name, out string wrong)
    {
        if (!_databases.TryGetValue(name, out var found))
        {
            wrong = $"no database is named '{name}'";
            return null;
        }

        wrong = found.Options.Wrong ?? string.Empty;
        return found.Database;
    }

    public void Dispose()
    {
        foreach (var source in _sources)
        {
            if (source.IsValueCreated)
            {
                source.Value.Dispose();
            }
        }
    }
}
