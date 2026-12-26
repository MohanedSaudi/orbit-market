using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Infrastructure.Disputes;

namespace Orbit.Modules.Payments.IntegrationTests.Disputes;

public sealed class DapperDisputeReadRepositoryTests
{
    [Fact]
    public async Task GetChargebackAsync_WhenReaderReturnsUtcDateTimeForEvidenceSubmittedAt_MapsToChargebackDto()
    {
        Guid chargebackId = Guid.CreateVersion7();
        Guid paymentIntentId = Guid.CreateVersion7();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        Guid evidenceId = Guid.CreateVersion7();
        Guid submittedBy = Guid.CreateVersion7();
        DateTime openedAtUtc = new(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);
        DateTime dueAtUtc = new(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);
        DateTime submittedAtUtc = new(2026, 12, 11, 14, 45, 0, DateTimeKind.Utc);

        (string Name, object Value)[] chargebackRow =
        [
            ("ChargebackId", chargebackId),
            ("PaymentIntentId", paymentIntentId),
            ("OrderGroupId", orderGroupId),
            ("SubOrderId", subOrderId),
            ("VendorId", vendorId),
            ("ProviderName", "Paymob"),
            ("ProviderDisputeId", "cb-123"),
            ("DisputedAmountMinorUnits", 25_000L),
            ("CurrencyCode", "EGP"),
            ("ReasonCode", "fraud"),
            ("Reason", "Unauthorized card transaction"),
            ("Status", "EvidenceSubmitted"),
            ("HoldJournalEntryId", DBNull.Value),
            ("OpenedAt", openedAtUtc),
            ("EvidenceDueAt", dueAtUtc),
            ("EvidenceSubmittedAt", submittedAtUtc),
        ];

        (string Name, object Value)[] evidenceRow =
        [
            ("EvidenceId", evidenceId),
            ("EvidenceType", "DeliveryReceipt"),
            ("Summary", "Signed courier POD"),
            ("DocumentUri", "https://cdn.orbit.test/pod.pdf"),
            ("SubmittedBy", submittedBy),
            ("SubmittedAt", submittedAtUtc),
        ];

        var repository = new DapperDisputeReadRepository(
            new FakeDbConnectionFactory([chargebackRow, evidenceRow]));

        ChargebackDto? result = await repository.GetChargebackAsync(chargebackId, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(chargebackId, result.ChargebackId);
        Assert.Equal(new DateTimeOffset(openedAtUtc, TimeSpan.Zero), result.OpenedAt);
        ChargebackEvidenceDto evidence = Assert.Single(result.Evidences);
        Assert.Equal(evidenceId, evidence.EvidenceId);
        Assert.Equal("DeliveryReceipt", evidence.EvidenceType);
        Assert.Equal("Signed courier POD", evidence.Summary);
        Assert.Equal("https://cdn.orbit.test/pod.pdf", evidence.DocumentUri);
        Assert.Equal(submittedBy, evidence.SubmittedBy);
        Assert.Equal(new DateTimeOffset(submittedAtUtc, TimeSpan.Zero), evidence.SubmittedAt);
    }

    [Fact]
    public async Task GetSupportRefundAsync_WhenReaderReturnsUtcDateTimeForAuditOccurredAt_MapsToSupportRefundRequestDto()
    {
        Guid supportRefundRequestId = Guid.CreateVersion7();
        Guid paymentIntentId = Guid.CreateVersion7();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        Guid requestedBy = Guid.CreateVersion7();
        Guid auditEntryId = Guid.CreateVersion7();
        DateTime createdAtUtc = new(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
        DateTime occurredAtUtc = new(2026, 12, 12, 10, 5, 0, DateTimeKind.Utc);

        (string Name, object Value)[] refundRow =
        [
            ("SupportRefundRequestId", supportRefundRequestId),
            ("PaymentIntentId", paymentIntentId),
            ("OrderGroupId", orderGroupId),
            ("SubOrderId", subOrderId),
            ("BuyerId", buyerId),
            ("VendorId", vendorId),
            ("RefundAmountMinorUnits", 12_000L),
            ("AgentLimitMinorUnits", 50_000L),
            ("CurrencyCode", "EGP"),
            ("FundingSource", "Platform"),
            ("Status", "PendingApproval"),
            ("Reason", "Damaged item compensation"),
            ("RequestedBy", requestedBy),
            ("RequestedByRole", "SupportAgent"),
            ("ApprovedBy", DBNull.Value),
            ("ApprovedByRole", DBNull.Value),
            ("ApprovedAt", DBNull.Value),
            ("RejectedBy", DBNull.Value),
            ("RejectionReason", DBNull.Value),
            ("RejectedAt", DBNull.Value),
            ("RefundJournalEntryId", DBNull.Value),
            ("CreatedAt", createdAtUtc),
        ];

        (string Name, object Value)[] auditRow =
        [
            ("AuditEntryId", auditEntryId),
            ("Action", "Requested"),
            ("ActorId", requestedBy),
            ("ActorRole", "SupportAgent"),
            ("Note", "Buyer attached damage photos"),
            ("AmountMinorUnits", 12_000L),
            ("CurrencyCode", "EGP"),
            ("FundingSource", "Platform"),
            ("OccurredAt", occurredAtUtc),
        ];

        var repository = new DapperDisputeReadRepository(
            new FakeDbConnectionFactory([refundRow, auditRow]));

        SupportRefundRequestDto? result = await repository.GetSupportRefundAsync(
            supportRefundRequestId,
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(supportRefundRequestId, result.SupportRefundRequestId);
        Assert.Equal(new DateTimeOffset(createdAtUtc, TimeSpan.Zero), result.CreatedAt);
        SupportRefundAuditEntryDto entry = Assert.Single(result.AuditEntries);
        Assert.Equal(auditEntryId, entry.AuditEntryId);
        Assert.Equal("Requested", entry.Action);
        Assert.Equal(requestedBy, entry.ActorId);
        Assert.Equal("SupportAgent", entry.ActorRole);
        Assert.Equal("Buyer attached damage photos", entry.Note);
        Assert.Equal(12_000L, entry.AmountMinorUnits);
        Assert.Equal("EGP", entry.CurrencyCode);
        Assert.Equal("Platform", entry.FundingSource);
        Assert.Equal(new DateTimeOffset(occurredAtUtc, TimeSpan.Zero), entry.OccurredAt);
    }

    private sealed class FakeDbConnectionFactory(IReadOnlyList<(string Name, object Value)[]> resultSets) : IDbConnectionFactory
    {
        public ValueTask<DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<DbConnection>(new FakeDbConnection(resultSets));

        public ValueTask<DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeDbConnection(IReadOnlyList<(string Name, object Value)[]> resultSets) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Open;

        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;

        public override string Database => "fake";

        public override string DataSource => "fake";

        public override string ServerVersion => "1.0";

        public override ConnectionState State => _state;

        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

        public override void Close() => _state = ConnectionState.Closed;

        public override void Open() => _state = ConnectionState.Open;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => new FakeDbCommand(this, resultSets);
    }

    private sealed class FakeDbCommand(
        FakeDbConnection connection,
        IReadOnlyList<(string Name, object Value)[]> resultSets) : DbCommand
    {
        private readonly FakeParameterCollection _parameters = new();

        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; } = CommandType.Text;

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; } = connection;

        protected override DbParameterCollection DbParameterCollection => _parameters;

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override int ExecuteNonQuery() => throw new NotSupportedException();

        public override object? ExecuteScalar() => throw new NotSupportedException();

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => new FakeDbParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
            new FakeDbDataReader(resultSets);
    }

    private sealed class FakeDbParameter : DbParameter
    {
        public override DbType DbType { get; set; }

        public override ParameterDirection Direction { get; set; }

        public override bool IsNullable { get; set; }

        [AllowNull]
        public override string ParameterName { get; set; } = string.Empty;

        public override int Size { get; set; }

        [AllowNull]
        public override string SourceColumn { get; set; } = string.Empty;

        public override bool SourceColumnNullMapping { get; set; }

        public override object? Value { get; set; }

        public override void ResetDbType()
        {
        }
    }

    private sealed class FakeParameterCollection : DbParameterCollection
    {
        private readonly List<DbParameter> _items = [];

        public override int Count => _items.Count;

        public override object SyncRoot => ((ICollection)_items).SyncRoot;

        public override int Add(object value)
        {
            _items.Add((DbParameter)value);
            return _items.Count - 1;
        }

        public override void AddRange(Array values)
        {
            foreach (object value in values)
            {
                Add(value);
            }
        }

        public override void Clear() => _items.Clear();

        public override bool Contains(object value) => _items.Contains((DbParameter)value);

        public override bool Contains(string value) => _items.Any(p => p.ParameterName == value);

        public override void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);

        public override IEnumerator GetEnumerator() => _items.GetEnumerator();

        public override int IndexOf(object value) => _items.IndexOf((DbParameter)value);

        public override int IndexOf(string parameterName) => _items.FindIndex(p => p.ParameterName == parameterName);

        public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);

        public override void Remove(object value) => _items.Remove((DbParameter)value);

        public override void RemoveAt(int index) => _items.RemoveAt(index);

        public override void RemoveAt(string parameterName)
        {
            int index = IndexOf(parameterName);
            if (index >= 0)
            {
                _items.RemoveAt(index);
            }
        }

        protected override DbParameter GetParameter(int index) => _items[index];

        protected override DbParameter GetParameter(string parameterName) => _items[IndexOf(parameterName)];

        protected override void SetParameter(int index, DbParameter value) => _items[index] = value;

        protected override void SetParameter(string parameterName, DbParameter value) => _items[IndexOf(parameterName)] = value;
    }

    private sealed class FakeDbDataReader(IReadOnlyList<(string Name, object Value)[]> resultSets) : DbDataReader
    {
        private int _resultIndex;
        private bool _hasRead;

        private (string Name, object Value)[] CurrentRow => resultSets[_resultIndex];

        public override object this[int ordinal] => GetValue(ordinal);

        public override object this[string name] => GetValue(GetOrdinal(name));

        public override int Depth => 0;

        public override int FieldCount => CurrentRow.Length;

        public override bool HasRows => _resultIndex < resultSets.Count;

        public override bool IsClosed => false;

        public override int RecordsAffected => -1;

        public override bool GetBoolean(int ordinal) => (bool)CurrentRow[ordinal].Value;

        public override byte GetByte(int ordinal) => (byte)CurrentRow[ordinal].Value;

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
            throw new NotSupportedException();

        public override char GetChar(int ordinal) => (char)CurrentRow[ordinal].Value;

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
            throw new NotSupportedException();

        public override string GetDataTypeName(int ordinal) => GetFieldType(ordinal).Name;

        public override DateTime GetDateTime(int ordinal) => (DateTime)CurrentRow[ordinal].Value;

        public override decimal GetDecimal(int ordinal) => (decimal)CurrentRow[ordinal].Value;

        public override double GetDouble(int ordinal) => (double)CurrentRow[ordinal].Value;

        public override Type GetFieldType(int ordinal) =>
            CurrentRow[ordinal].Value is DBNull or null ? typeof(object) : CurrentRow[ordinal].Value.GetType();

        public override float GetFloat(int ordinal) => (float)CurrentRow[ordinal].Value;

        public override Guid GetGuid(int ordinal) => (Guid)CurrentRow[ordinal].Value;

        public override short GetInt16(int ordinal) => (short)CurrentRow[ordinal].Value;

        public override int GetInt32(int ordinal) => (int)CurrentRow[ordinal].Value;

        public override long GetInt64(int ordinal) => (long)CurrentRow[ordinal].Value;

        public override string GetName(int ordinal) => CurrentRow[ordinal].Name;

        public override int GetOrdinal(string name)
        {
            for (int i = 0; i < CurrentRow.Length; i++)
            {
                if (string.Equals(CurrentRow[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            throw new ArgumentOutOfRangeException(nameof(name), name, "Column not found.");
        }

        public override string GetString(int ordinal) => (string)CurrentRow[ordinal].Value;

        public override object GetValue(int ordinal) => CurrentRow[ordinal].Value;

        public override int GetValues(object[] values)
        {
            int count = Math.Min(values.Length, CurrentRow.Length);
            for (int i = 0; i < count; i++)
            {
                values[i] = CurrentRow[i].Value;
            }

            return count;
        }

        public override bool IsDBNull(int ordinal) => CurrentRow[ordinal].Value is DBNull or null;

        public override bool NextResult()
        {
            if (_resultIndex + 1 >= resultSets.Count)
            {
                return false;
            }

            _resultIndex++;
            _hasRead = false;
            return true;
        }

        public override bool Read()
        {
            if (_hasRead)
            {
                return false;
            }

            _hasRead = true;
            return true;
        }

        public override IEnumerator GetEnumerator() => throw new NotSupportedException();
    }
}
