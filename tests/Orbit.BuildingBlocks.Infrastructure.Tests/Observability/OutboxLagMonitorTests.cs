using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Worker.Observability;
using Orbit.Worker.Outbox;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Observability;

public sealed class OutboxLagMonitorTests
{
    [Fact]
    public async Task SampleAllAsync_ExcludesQuarantinedRowsFromLagQuery()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CapturingConnectionFactory connectionFactory = new();
        OutboxSchemaRegistration registration = new("orders", "ordering", connectionFactory);
        OutboxLagMonitor monitor = new(
            [registration],
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero)),
            NullLogger<OutboxLagMonitor>.Instance);

        await monitor.SampleAllAsync(ct);

        string sql = Assert.Single(connectionFactory.ExecutedSql);
        Assert.Contains("FROM \"ordering\".outbox_messages", sql, StringComparison.Ordinal);
        Assert.Contains("processed_at IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("quarantined_at IS NULL", sql, StringComparison.Ordinal);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class CapturingConnectionFactory : IDbConnectionFactory
    {
        public List<string> ExecutedSql { get; } = [];

        public ValueTask<DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<DbConnection>(new CapturingDbConnection(ExecutedSql));

        public ValueTask<DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<DbConnection>(new CapturingDbConnection(ExecutedSql));
    }

    private sealed class CapturingDbConnection(List<string> executedSql) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Open;

        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;

        public override string Database => "orbit_test";

        public override string DataSource => "in-memory";

        public override string ServerVersion => "18.0";

        public override ConnectionState State => _state;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close() => _state = ConnectionState.Closed;

        public override void Open() => _state = ConnectionState.Open;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => new CapturingDbCommand(executedSql);
    }

    private sealed class CapturingDbCommand(List<string> executedSql) : DbCommand
    {
        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; }

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; }

        protected override DbParameterCollection DbParameterCollection { get; } = new EmptyParameterCollection();

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override int ExecuteNonQuery() => 0;

        public override object? ExecuteScalar() => null;

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            executedSql.Add(CommandText);
            return new SingleLagRowDataReader();
        }
    }

    private sealed class SingleLagRowDataReader : DbDataReader
    {
        private bool _read;

        public override int FieldCount => 2;

        public override bool HasRows => true;

        public override bool IsClosed => false;

        public override int RecordsAffected => 0;

        public override int Depth => 0;

        public override object this[int ordinal] => GetValue(ordinal);

        public override object this[string name] => GetValue(GetOrdinal(name));

        public override bool Read()
        {
            if (_read)
            {
                return false;
            }

            _read = true;
            return true;
        }

        public override bool NextResult() => false;

        public override string GetName(int ordinal) => ordinal == 0 ? "PendingCount" : "OldestOccurredAt";

        public override int GetOrdinal(string name) => string.Equals(name, "PendingCount", StringComparison.OrdinalIgnoreCase) ? 0 : 1;

        public override Type GetFieldType(int ordinal) => ordinal == 0 ? typeof(long) : typeof(DateTimeOffset);

        public override string GetDataTypeName(int ordinal) => ordinal == 0 ? "bigint" : "timestamptz";

        public override object GetValue(int ordinal) => ordinal == 0 ? 0L : DBNull.Value;

        public override int GetValues(object[] values)
        {
            values[0] = 0L;
            values[1] = DBNull.Value;
            return 2;
        }

        public override bool IsDBNull(int ordinal) => ordinal != 0;

        public override bool GetBoolean(int ordinal) => throw new NotSupportedException();

        public override byte GetByte(int ordinal) => throw new NotSupportedException();

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        public override char GetChar(int ordinal) => throw new NotSupportedException();

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();

        public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

        public override double GetDouble(int ordinal) => throw new NotSupportedException();

        public override float GetFloat(int ordinal) => throw new NotSupportedException();

        public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

        public override short GetInt16(int ordinal) => throw new NotSupportedException();

        public override int GetInt32(int ordinal) => throw new NotSupportedException();

        public override long GetInt64(int ordinal) => ordinal == 0 ? 0L : throw new NotSupportedException();

        public override string GetString(int ordinal) => throw new NotSupportedException();

        public override System.Collections.IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    private sealed class EmptyParameterCollection : DbParameterCollection
    {
        public override int Count => 0;

        public override object SyncRoot => this;

        public override int Add(object value) => 0;

        public override void AddRange(Array values)
        {
        }

        public override void Clear()
        {
        }

        public override bool Contains(object value) => false;

        public override bool Contains(string value) => false;

        public override void CopyTo(Array array, int index)
        {
        }

        public override System.Collections.IEnumerator GetEnumerator() => Array.Empty<object>().GetEnumerator();

        public override int IndexOf(object value) => -1;

        public override int IndexOf(string parameterName) => -1;

        public override void Insert(int index, object value)
        {
        }

        public override void Remove(object value)
        {
        }

        public override void RemoveAt(int index)
        {
        }

        public override void RemoveAt(string parameterName)
        {
        }

        protected override DbParameter GetParameter(int index) => throw new NotSupportedException();

        protected override DbParameter GetParameter(string parameterName) => throw new NotSupportedException();

        protected override void SetParameter(int index, DbParameter value)
        {
        }

        protected override void SetParameter(string parameterName, DbParameter value)
        {
        }
    }
}
