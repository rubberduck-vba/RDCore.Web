using System.Text.Json.Nodes;

namespace RDCore.Web.Runtime.Data;

// one row of the rows, by its index from 0.
internal sealed class RDWebRow(RDWebRows rows, int index)
{
    public RDWebRows Rows => rows;

    public int Index => index;
}

// the rows a command returned, all read, and the number of rows it changed.
internal sealed class RDWebRows
{
    private readonly Dictionary<string, int> _columns = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<JsonNode?[]> _rows;

    public RDWebRows(string[] columns, List<JsonNode?[]> rows, int affected)
    {
        for (var i = 0; i < columns.Length; i++)
        {
            // the first column of a name.
            _columns.TryAdd(columns[i], i);
        }

        _rows = rows;
        Affected = affected;
    }

    public int Count => _rows.Count;

    public int Affected { get; }

    // the value of a column of a row, by its index from 0: false for a column the rows don't have. Null is the database's NULL.
    public bool TryGet(int row, string column, out JsonNode? value)
    {
        var found = _columns.TryGetValue(column, out var index);
        value = found ? _rows[row][index] : null;
        return found;
    }
}
