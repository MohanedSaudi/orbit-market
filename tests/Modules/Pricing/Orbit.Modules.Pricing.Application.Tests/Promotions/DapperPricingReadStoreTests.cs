using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Infrastructure.Promotions;

namespace Orbit.Modules.Pricing.Application.Tests.Promotions;

public sealed class DapperPricingReadStoreTests
{
    [Fact]
    public async Task ListPlatformCampaignsAsync_WhenReaderReturnsUtcDateTime_MapsToPlatformCampaignDto()
    {
        Guid campaignId = Guid.CreateVersion7();
        DateTime startsAtUtc = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        DateTime endsAtUtc = new(2026, 12, 31, 23, 59, 59, DateTimeKind.Utc);
        DateTime createdAtUtc = new(2026, 11, 20, 8, 15, 0, DateTimeKind.Utc);
        DateTime updatedAtUtc = new(2026, 11, 25, 10, 30, 0, DateTimeKind.Utc);

        (string Name, object Value)[] row =
        [
            ("CampaignId", campaignId),
            ("Name", "Winter Sale"),
            ("Description", "Platform-wide winter campaign"),
            ("StartsAt", startsAtUtc),
            ("EndsAt", endsAtUtc),
            ("IsActive", true),
            ("Funding", "Platform"),
            ("CreatedAt", createdAtUtc),
            ("UpdatedAt", updatedAtUtc),
        ];

        var store = new DapperPricingReadStore(new FakeDbConnectionFactory(row));

        IReadOnlyList<PlatformCampaignDto> results = await store.ListPlatformCampaignsAsync(
            activeOnly: true,
            limit: 10,
            CancellationToken.None);

        PlatformCampaignDto dto = Assert.Single(results);
        Assert.Equal(campaignId, dto.CampaignId);
        Assert.Equal("Winter Sale", dto.Name);
        Assert.Equal("Platform-wide winter campaign", dto.Description);
        Assert.Equal(new DateTimeOffset(startsAtUtc, TimeSpan.Zero), dto.StartsAt);
        Assert.Equal(new DateTimeOffset(endsAtUtc, TimeSpan.Zero), dto.EndsAt);
        Assert.True(dto.IsActive);
        Assert.Equal("Platform", dto.Funding);
        Assert.Equal(new DateTimeOffset(createdAtUtc, TimeSpan.Zero), dto.CreatedAt);
        Assert.Equal(new DateTimeOffset(updatedAtUtc, TimeSpan.Zero), dto.UpdatedAt);
    }

    [Fact]
    public async Task GetCouponByIdAsync_WhenReaderReturnsUtcDateTime_MapsToCouponDto()
    {
        Guid couponId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        DateTime startsAtUtc = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        DateTime endsAtUtc = new(2026, 12, 15, 23, 59, 59, DateTimeKind.Utc);
        DateTime createdAtUtc = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
        DateTime updatedAtUtc = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

        (string Name, object Value)[] row = CreateCouponRow(
            couponId,
            storeId,
            startsAtUtc,
            endsAtUtc,
            createdAtUtc,
            updatedAtUtc);

        var store = new DapperPricingReadStore(new FakeDbConnectionFactory(row));

        CouponDto? dto = await store.GetCouponByIdAsync(couponId, CancellationToken.None);

        Assert.NotNull(dto);
        Assert.Equal(couponId, dto.CouponId);
        Assert.Equal(storeId, dto.StoreId);
        Assert.Equal("SAVE20", dto.Code);
        Assert.Equal(new DateTimeOffset(startsAtUtc, TimeSpan.Zero), dto.StartsAt);
        Assert.Equal(new DateTimeOffset(endsAtUtc, TimeSpan.Zero), dto.EndsAt);
        Assert.Equal(new DateTimeOffset(createdAtUtc, TimeSpan.Zero), dto.CreatedAt);
        Assert.Equal(new DateTimeOffset(updatedAtUtc, TimeSpan.Zero), dto.UpdatedAt);
    }

    [Fact]
    public async Task ListCouponsAsync_WhenReaderReturnsUtcDateTime_MapsToCouponDto()
    {
        Guid couponId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        DateTime startsAtUtc = new(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        DateTime endsAtUtc = new(2026, 12, 20, 23, 59, 59, DateTimeKind.Utc);
        DateTime createdAtUtc = new(2026, 11, 30, 11, 0, 0, DateTimeKind.Utc);
        DateTime updatedAtUtc = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);

        (string Name, object Value)[] row = CreateCouponRow(
            couponId,
            storeId,
            startsAtUtc,
            endsAtUtc,
            createdAtUtc,
            updatedAtUtc);

        var store = new DapperPricingReadStore(new FakeDbConnectionFactory(row));

        IReadOnlyList<CouponDto> results = await store.ListCouponsAsync(
            storeId,
            activeOnly: true,
            limit: 10,
            CancellationToken.None);

        CouponDto dto = Assert.Single(results);
        Assert.Equal(couponId, dto.CouponId);
        Assert.Equal(storeId, dto.StoreId);
        Assert.Equal("SAVE20", dto.Code);
        Assert.Equal(new DateTimeOffset(startsAtUtc, TimeSpan.Zero), dto.StartsAt);
        Assert.Equal(new DateTimeOffset(endsAtUtc, TimeSpan.Zero), dto.EndsAt);
        Assert.Equal(new DateTimeOffset(createdAtUtc, TimeSpan.Zero), dto.CreatedAt);
        Assert.Equal(new DateTimeOffset(updatedAtUtc, TimeSpan.Zero), dto.UpdatedAt);
    }

    private static (string Name, object Value)[] CreateCouponRow(
        Guid couponId,
        Guid storeId,
        DateTime startsAtUtc,
        DateTime endsAtUtc,
        DateTime createdAtUtc,
        DateTime updatedAtUtc) =>
        [
            ("CouponId", couponId),
            ("StoreId", storeId),
            ("Code", "SAVE20"),
            ("DiscountKind", "Percentage"),
            ("Percentage", 20m),
            ("FixedAmountMinorUnits", DBNull.Value),
            ("MaxDiscountMinorUnits", 5_000L),
            ("MinimumBasketMinorUnits", 10_000L),
            ("CurrencyCode", "EGP"),
            ("GlobalCap", 100),
            ("PerUserLimit", 1),
            ("UsedCount", 4),
            ("StartsAt", startsAtUtc),
            ("EndsAt", endsAtUtc),
            ("IsStackable", true),
            ("AllowFlashSaleItems", false),
            ("IsActive", true),
            ("CreatedAt", createdAtUtc),
            ("UpdatedAt", updatedAtUtc),
        ];

    private sealed class FakeDbConnectionFactory((string Name, object Value)[] row) : IDbConnectionFactory
    {
        public ValueTask<DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<DbConnection>(new FakeDbConnection(row));

        public ValueTask<DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeDbConnection((string Name, object Value)[] row) : DbConnection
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

        protected override DbCommand CreateDbCommand() => new FakeDbCommand(this, row);
    }

    private sealed class FakeDbCommand(FakeDbConnection connection, (string Name, object Value)[] row) : DbCommand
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
            new FakeDbDataReader(row);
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

    private sealed class FakeDbDataReader((string Name, object Value)[] row) : DbDataReader
    {
        private bool _hasRead;

        public override object this[int ordinal] => GetValue(ordinal);

        public override object this[string name] => GetValue(GetOrdinal(name));

        public override int Depth => 0;

        public override int FieldCount => row.Length;

        public override bool HasRows => true;

        public override bool IsClosed => false;

        public override int RecordsAffected => -1;

        public override bool GetBoolean(int ordinal) => (bool)row[ordinal].Value;

        public override byte GetByte(int ordinal) => (byte)row[ordinal].Value;

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
            throw new NotSupportedException();

        public override char GetChar(int ordinal) => (char)row[ordinal].Value;

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
            throw new NotSupportedException();

        public override string GetDataTypeName(int ordinal) => GetFieldType(ordinal).Name;

        public override DateTime GetDateTime(int ordinal) => (DateTime)row[ordinal].Value;

        public override decimal GetDecimal(int ordinal) => (decimal)row[ordinal].Value;

        public override double GetDouble(int ordinal) => (double)row[ordinal].Value;

        public override Type GetFieldType(int ordinal) =>
            row[ordinal].Value is DBNull or null ? typeof(object) : row[ordinal].Value.GetType();

        public override float GetFloat(int ordinal) => (float)row[ordinal].Value;

        public override Guid GetGuid(int ordinal) => (Guid)row[ordinal].Value;

        public override short GetInt16(int ordinal) => (short)row[ordinal].Value;

        public override int GetInt32(int ordinal) => (int)row[ordinal].Value;

        public override long GetInt64(int ordinal) => (long)row[ordinal].Value;

        public override string GetName(int ordinal) => row[ordinal].Name;

        public override int GetOrdinal(string name)
        {
            for (int i = 0; i < row.Length; i++)
            {
                if (string.Equals(row[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            throw new ArgumentOutOfRangeException(nameof(name), name, "Column not found.");
        }

        public override string GetString(int ordinal) => (string)row[ordinal].Value;

        public override object GetValue(int ordinal) => row[ordinal].Value;

        public override int GetValues(object[] values)
        {
            int count = Math.Min(values.Length, row.Length);
            for (int i = 0; i < count; i++)
            {
                values[i] = row[i].Value;
            }

            return count;
        }

        public override bool IsDBNull(int ordinal) => row[ordinal].Value is DBNull or null;

        public override bool NextResult() => false;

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
