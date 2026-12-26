using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Application.Tests.Persistence;

public sealed class DapperAdsReadStoreTests
{
    [Fact]
    public async Task GetActiveAuctionCandidatesAsync_ParsesJsonProductIdsAndHandlesMalformedJson()
    {
        Guid campaignId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid productId = Guid.CreateVersion7();
        (string Name, object Value)[] row =
        [
            ("CampaignId", campaignId),
            ("StoreId", storeId),
            ("MaxCpcMinorUnits", 350L),
            ("CurrencyCode", "EGP"),
            ("TargetingProductIdsJson", $"[\"{productId:D}\"]"),
        ];

        DapperAdsReadStore store = new(new FakeDbConnectionFactory(row));
        IReadOnlyList<AuctionCandidateRecord> result = await store.GetActiveAuctionCandidatesAsync(
            "Shoes",
            Guid.CreateVersion7(),
            new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero),
            CancellationToken.None);

        AuctionCandidateRecord candidate = Assert.Single(result);
        Assert.Equal(campaignId, candidate.CampaignId);
        Assert.Equal(storeId, candidate.StoreId);
        Assert.Equal(350L, candidate.MaxCpcMinorUnits);
        Assert.Equal("EGP", candidate.CurrencyCode);
        Assert.Equal([productId], candidate.ProductIds);

        (string Name, object Value)[] badJsonRow =
        [
            ("CampaignId", campaignId),
            ("StoreId", storeId),
            ("MaxCpcMinorUnits", 350L),
            ("CurrencyCode", "EGP"),
            ("TargetingProductIdsJson", "{not-json"),
        ];
        IReadOnlyList<AuctionCandidateRecord> badJsonResult = await new DapperAdsReadStore(new FakeDbConnectionFactory(badJsonRow))
            .GetActiveAuctionCandidatesAsync(null, null, DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Empty(Assert.Single(badJsonResult).ProductIds);
    }

    [Fact]
    public async Task GetActivePlacementsAsync_WhenReaderReturnsUtcDateTime_MapsToDto()
    {
        Guid bookingId = Guid.CreateVersion7();
        Guid slotId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        DateTime startsAtUtc = new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);
        DateTime endsAtUtc = new(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc);

        (string Name, object Value)[] row =
        [
            ("BookingId", bookingId),
            ("SlotId", slotId),
            ("StoreId", storeId),
            ("StartsAt", startsAtUtc),
            ("EndsAt", endsAtUtc),
            ("TotalFeeMinorUnits", 250_000L),
            ("CurrencyCode", "EGP"),
            ("CreativeUrl", "https://cdn.orbit.example/banner.png"),
            ("Status", "Active"),
        ];

        DapperAdsReadStore store = new(new FakeDbConnectionFactory(row));
        IReadOnlyList<PlacementBookingDto> results = await store.GetActivePlacementsAsync(
            "homepage_hero",
            new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero),
            CancellationToken.None);

        PlacementBookingDto dto = Assert.Single(results);
        Assert.Equal(bookingId, dto.BookingId);
        Assert.Equal(new DateTimeOffset(startsAtUtc, TimeSpan.Zero), dto.StartsAt);
        Assert.Equal(new DateTimeOffset(endsAtUtc, TimeSpan.Zero), dto.EndsAt);
        Assert.Equal("Active", dto.Status);
    }

    [Fact]
    public async Task GetPlacementSlotsAsync_MapsSlotDto()
    {
        Guid slotId = Guid.CreateVersion7();
        (string Name, object Value)[] row =
        [
            ("SlotId", slotId),
            ("Code", "homepage_hero"),
            ("NameEn", "Homepage Hero"),
            ("NameAr", "بانر الرئيسية"),
            ("DailyRateMinorUnits", 50_000L),
            ("CurrencyCode", "EGP"),
            ("MinDurationDays", 1),
            ("MaxDurationDays", 30),
            ("IsActive", true),
        ];

        DapperAdsReadStore store = new(new FakeDbConnectionFactory(row));
        PlacementSlotDto dto = Assert.Single(await store.GetPlacementSlotsAsync(true, CancellationToken.None));

        Assert.Equal(slotId, dto.SlotId);
        Assert.Equal("homepage_hero", dto.Code);
        Assert.Equal(50_000L, dto.DailyRateMinorUnits);
        Assert.True(dto.IsActive);
    }

    [Fact]
    public async Task GetPlacementCalendarAsync_WhenReaderReturnsUtcDateTime_MapsToDto()
    {
        Guid bookingId = Guid.CreateVersion7();
        Guid slotId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        DateTime startsAtUtc = new(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);
        DateTime endsAtUtc = new(2026, 12, 29, 0, 0, 0, DateTimeKind.Utc);

        (string Name, object Value)[] row =
        [
            ("BookingId", bookingId),
            ("SlotId", slotId),
            ("StoreId", storeId),
            ("StartsAt", startsAtUtc),
            ("EndsAt", endsAtUtc),
            ("TotalFeeMinorUnits", 150_000L),
            ("CurrencyCode", "EGP"),
            ("CreativeUrl", DBNull.Value),
            ("Status", "Booked"),
        ];

        DapperAdsReadStore store = new(new FakeDbConnectionFactory(row));
        PlacementBookingDto dto = Assert.Single(await store.GetPlacementCalendarAsync(
            slotId,
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
            CancellationToken.None));

        Assert.Equal(bookingId, dto.BookingId);
        Assert.Null(dto.CreativeUrl);
        Assert.Equal(new DateTimeOffset(startsAtUtc, TimeSpan.Zero), dto.StartsAt);
        Assert.Equal(new DateTimeOffset(endsAtUtc, TimeSpan.Zero), dto.EndsAt);
    }

    [Fact]
    public async Task GetWalletAndEntriesAsync_WhenReaderReturnsUtcDateTime_MapsToDtos()
    {
        Guid walletId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid entryId = Guid.CreateVersion7();
        DateTime updatedAtUtc = new(2026, 12, 25, 11, 0, 0, DateTimeKind.Utc);
        DateTime occurredAtUtc = new(2026, 12, 25, 10, 30, 0, DateTimeKind.Utc);

        (string Name, object Value)[] walletRow =
        [
            ("WalletId", walletId),
            ("StoreId", storeId),
            ("BalanceMinorUnits", 80_000L),
            ("LowBalanceThresholdMinorUnits", 5_000L),
            ("CurrencyCode", "EGP"),
            ("UpdatedAt", updatedAtUtc),
        ];

        AdWalletDto? wallet = await new DapperAdsReadStore(new FakeDbConnectionFactory(walletRow))
            .GetWalletByStoreIdAsync(storeId, CancellationToken.None);

        Assert.NotNull(wallet);
        Assert.Equal(walletId, wallet.WalletId);
        Assert.Equal(new DateTimeOffset(updatedAtUtc, TimeSpan.Zero), wallet.UpdatedAt);

        (string Name, object Value)[] entryRow =
        [
            ("EntryId", entryId),
            ("WalletId", walletId),
            ("Direction", "Credit"),
            ("Kind", "TopUp"),
            ("AmountMinorUnits", 80_000L),
            ("BalanceAfterMinorUnits", 80_000L),
            ("CurrencyCode", "EGP"),
            ("Reference", "topup:abc"),
            ("OccurredAt", occurredAtUtc),
        ];

        WalletEntryDto entry = Assert.Single(await new DapperAdsReadStore(new FakeDbConnectionFactory(entryRow))
            .GetRecentWalletEntriesAsync(walletId, 25, CancellationToken.None));

        Assert.Equal(entryId, entry.EntryId);
        Assert.Equal(new DateTimeOffset(occurredAtUtc, TimeSpan.Zero), entry.OccurredAt);
    }

    [Fact]
    public async Task GetCampaignByIdAndStoreCampaignsAsync_WhenReaderReturnsUtcDateTimeAndDateOnly_MapsToDtos()
    {
        Guid campaignId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        DateOnly budgetDate = new(2026, 12, 25);
        DateTime scheduleStartUtc = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        DateTime scheduleEndUtc = new(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);

        (string Name, object Value)[] campaignRow =
        [
            ("CampaignId", campaignId),
            ("StoreId", storeId),
            ("Name", "Winter Boost"),
            ("Status", "Active"),
            ("MaxCpcMinorUnits", 250L),
            ("DailyBudgetLimitMinorUnits", 10_000L),
            ("DailyBudgetSpentMinorUnits", 1_500L),
            ("CurrencyCode", "EGP"),
            ("BudgetDate", budgetDate),
            ("ScheduleStartsAt", scheduleStartUtc),
            ("ScheduleEndsAt", scheduleEndUtc),
        ];

        CampaignDto? campaign = await new DapperAdsReadStore(new FakeDbConnectionFactory(campaignRow))
            .GetCampaignByIdAsync(campaignId, CancellationToken.None);

        Assert.NotNull(campaign);
        Assert.Equal(campaignId, campaign.CampaignId);
        Assert.Equal(budgetDate, campaign.BudgetDate);
        Assert.Equal(new DateTimeOffset(scheduleStartUtc, TimeSpan.Zero), campaign.ScheduleStartsAt);
        Assert.Equal(new DateTimeOffset(scheduleEndUtc, TimeSpan.Zero), campaign.ScheduleEndsAt);

        (string Name, object Value)[] perfRow =
        [
            .. campaignRow,
            ("Impressions", 0L),
            ("Clicks", 6L),
            ("SpendMinorUnits", 1_500L),
            ("Conversions", 0L),
            ("RevenueMinorUnits", 0L),
        ];

        CampaignPerformanceDto perf = Assert.Single(await new DapperAdsReadStore(new FakeDbConnectionFactory(perfRow))
            .GetStoreCampaignsAsync(storeId, CancellationToken.None));

        Assert.Equal(6L, perf.Clicks);
        Assert.Equal(1_500L, perf.SpendMinorUnits);
        Assert.Equal(budgetDate, perf.BudgetDate);
        Assert.Equal(new DateTimeOffset(scheduleStartUtc, TimeSpan.Zero), perf.ScheduleStartsAt);
    }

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
