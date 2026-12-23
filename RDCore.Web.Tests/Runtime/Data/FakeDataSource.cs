using Npgsql;
using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace RDCore.Web.Tests.Runtime.Data;

// a database in memory, which RDWebDatabase reads in place of a server: the result sets it answers with, what each phase does first (fail, or wait for the
// run's cancellation), and what was done to it.
internal sealed class FakeDataSource(params FakeResult[] results) : DbDataSource
{
    public Func<CancellationToken, Task> Opening { get; set; } = _ => Task.CompletedTask;

    public Func<CancellationToken, Task> Running { get; set; } = _ => Task.CompletedTask;

    public Func<CancellationToken, Task> Reading { get; set; } = _ => Task.CompletedTask;

    public Func<CancellationToken, Task> Advancing { get; set; } = _ => Task.CompletedTask;

    public Action Closing { get; set; } = () => { };

    public int RecordsAffected { get; set; } = -1;

    public FakeResult[] Results => results;

    public string? CommandText { get; set; }

    // the parameters of the command, in order.
    public NpgsqlParameter[] Parameters { get; set; } = [];

    public int Opened { get; set; }

    public int Closed { get; set; }

    public int Cancels { get; set; }

    public int RowsRead { get; set; }

    // completed once a phase waits for the run's cancellation.
    public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task WaitAsync(CancellationToken run)
    {
        Waiting.SetResult();
        await Task.Delay(Timeout.Infinite, run);
    }

    public override string ConnectionString => string.Empty;

    protected override DbConnection CreateDbConnection() => new FakeConnection(this);
}

// a result set: its columns, each with the data type name and field type a reader answers with, and its rows.
internal sealed class FakeResult(params (string Name, string TypeName, Type Type)[] columns)
{
    public (string Name, string TypeName, Type Type)[] Columns => columns;

    public List<object[]> Rows { get; } = [];

    // a data type the client has no .NET type for, and throws when asked for one.
    public string? Unmapped { get; init; }

    // what reading a value throws, by row and column.
    public Func<int, int, Exception?> Thrown { get; init; } = (_, _) => null;

    public FakeResult With(params object[] values)
    {
        Rows.Add(values);
        return this;
    }
}

internal sealed class FakeConnection(FakeDataSource source) : DbConnection
{
    private ConnectionState _state = ConnectionState.Closed;

    [AllowNull]
    public override string ConnectionString { get; set; } = string.Empty;

    public override string Database => string.Empty;

    public override string DataSource => string.Empty;

    public override string ServerVersion => string.Empty;

    public override ConnectionState State => _state;

    public override async Task OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await source.Opening(cancellationToken);
        _state = ConnectionState.Open;
        source.Opened++;
    }

    public override void Close()
    {
        if (_state == ConnectionState.Open)
        {
            _state = ConnectionState.Closed;
            source.Closed++;
        }
    }

    protected override void Dispose(bool disposing)
    {
        Close();
        base.Dispose(disposing);
    }

    public override void Open() => throw new AssertFailedException("the library opens asynchronously");

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new AssertFailedException("no transaction");

    protected override DbCommand CreateDbCommand() => new FakeCommand(source);
}

internal sealed class FakeCommand(FakeDataSource source) : DbCommand
{
    // a real one, since only its own command makes the client's collection. It connects to nothing.
    private readonly NpgsqlCommand _parameters = new();

    [AllowNull]
    public override string CommandText { get; set; } = string.Empty;

    public override int CommandTimeout { get; set; }

    public override CommandType CommandType { get; set; }

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; }

    protected override DbConnection? DbConnection { get; set; }

    protected override DbParameterCollection DbParameterCollection => _parameters.Parameters;

    protected override DbTransaction? DbTransaction { get; set; }

    public override void Cancel() => source.Cancels++;

    public override int ExecuteNonQuery() => throw new NotSupportedException();

    public override object? ExecuteScalar() => throw new NotSupportedException();

    public override void Prepare() => throw new NotSupportedException();

    protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new AssertFailedException("the library reads asynchronously");

    protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
    {
        source.CommandText = CommandText;
        source.Parameters = _parameters.Parameters.ToArray();
        await source.Running(cancellationToken);
        return new FakeReader(source);
    }
}

internal sealed class FakeReader(FakeDataSource source) : DbDataReader
{
    private int _result;
    private int _row = -1;
    private bool _closed;

    private FakeResult? Result => _result < source.Results.Length ? source.Results[_result] : null;

    public override int FieldCount => Result?.Columns.Length ?? 0;

    // known once the reader is closed, as the library reads it.
    public override int RecordsAffected => _closed ? source.RecordsAffected : -2;

    public override bool IsClosed => _closed;

    public override int Depth => 0;

    public override bool HasRows => Result?.Rows.Count > 0;

    public override object this[int ordinal] => GetValue(ordinal);

    public override object this[string name] => throw new NotSupportedException();

    public override string GetName(int ordinal) => Result!.Columns[ordinal].Name;

    public override string GetDataTypeName(int ordinal) => Result!.Columns[ordinal].TypeName;

    public override Type GetFieldType(int ordinal)
        => Result!.Columns[ordinal].TypeName == Result.Unmapped
            ? throw new InvalidCastException("Reading as 'System.Object' is not supported")
            : Result.Columns[ordinal].Type;

    public override object GetValue(int ordinal)
        => Result!.Thrown(_row, ordinal) is { } thrown ? throw thrown : Result.Rows[_row][ordinal];

    public override bool Read() => throw new AssertFailedException("the library reads asynchronously");

    public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        await source.Reading(cancellationToken);
        if (Result is not { } result || _row + 1 >= result.Rows.Count)
        {
            return false;
        }

        _row++;
        source.RowsRead++;
        return true;
    }

    public override bool NextResult() => throw new AssertFailedException("the library reads asynchronously");

    public override async Task<bool> NextResultAsync(CancellationToken cancellationToken)
    {
        await source.Advancing(cancellationToken);
        (_result, _row) = (_result + 1, -1);
        return Result is not null;
    }

    public override void Close()
    {
        if (!_closed)
        {
            _closed = true;
            // closing a command that was not cancelled reads the rows it has left.
            if (source.Cancels == 0)
            {
                source.RowsRead += source.Results.Skip(_result).Sum(result => result.Rows.Count) - (Result is null ? 0 : _row + 1);
            }

            source.Closing();
        }
    }

    public override bool GetBoolean(int ordinal) => throw new NotSupportedException();

    public override byte GetByte(int ordinal) => throw new NotSupportedException();

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

    public override char GetChar(int ordinal) => throw new NotSupportedException();

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

    public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();

    public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

    public override double GetDouble(int ordinal) => throw new NotSupportedException();

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();

    public override float GetFloat(int ordinal) => throw new NotSupportedException();

    public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

    public override short GetInt16(int ordinal) => throw new NotSupportedException();

    public override int GetInt32(int ordinal) => throw new NotSupportedException();

    public override long GetInt64(int ordinal) => throw new NotSupportedException();

    public override int GetOrdinal(string name) => throw new NotSupportedException();

    public override string GetString(int ordinal) => throw new NotSupportedException();

    public override int GetValues(object[] values) => throw new NotSupportedException();

    public override bool IsDBNull(int ordinal) => throw new NotSupportedException();
}
