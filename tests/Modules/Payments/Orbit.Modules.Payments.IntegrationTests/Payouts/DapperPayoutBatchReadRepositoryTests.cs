using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Infrastructure.Payouts;
using Orbit.Modules.Payments.Presentation;

namespace Orbit.Modules.Payments.IntegrationTests.Payouts;

public sealed class DapperPayoutBatchReadRepositoryTests
{
    private static readonly string[] BatchColumns =
    [
        "Id",
        "IdempotencyKey",
        "CurrencyCode",
        "TotalAmountMinorUnits",
        "Status",
        "BuiltBy",
        "BuiltAt",
        "ReviewedBy",
        "ReviewedAt",
        "ApprovedBy",
        "ApprovedAt",
        "SendingStartedAt",
        "CompletedAt",
    ];

    private static readonly string[] LineColumns =
    [
        "Id",
        "PayoutBatchId",
        "VendorId",
        "BankAccountId",
        "MaskedIban",
        "AmountMinorUnits",
        "CurrencyCode",
        "LineIdempotencyKey",
        "Status",
        "BankTransferReference",
        "LedgerJournalEntryId",
        "FailureReason",
        "ProcessedAt",
    ];

    private static readonly DateTime BuiltAtOlderUtc = new(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime BuiltAtNewerUtc = new(2026, 12, 20, 14, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime ReviewedAtUtc = new(2026, 12, 20, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ProcessedAtUtc = new(2026, 12, 20, 16, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ListBatchesAsync_WhenReaderReturnsUtcDateTimes_MapsBatchesAndLinesNewestFirst()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid olderBatchId = Guid.CreateVersion7();
        Guid newerBatchId = Guid.CreateVersion7();
        Guid lineId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        Guid bankAccountId = Guid.CreateVersion7();
        Guid builtBy = Guid.CreateVersion7();
        Guid reviewedBy = Guid.CreateVersion7();
        Guid journalEntryId = Guid.CreateVersion7();

        (string Name, object Value)[][] batchRows =
        [
            BuildBatchRow(newerBatchId, "batch-2026-12-20", "EGP", 50_000L, "Reviewed", builtBy, BuiltAtNewerUtc, reviewedBy, ReviewedAtUtc),
            BuildBatchRow(olderBatchId, "batch-2026-12-10", "EGP", 25_000L, "Completed", builtBy, BuiltAtOlderUtc, reviewedBy, BuiltAtOlderUtc),
        ];

        (string Name, object Value)[][] lineRows =
        [
            BuildLineRow(lineId, newerBatchId, vendorId, bankAccountId, "EG38****1234", 50_000L, "EGP", "line-key-1", "Sent", "TRF-001", journalEntryId, null, ProcessedAtUtc),
        ];

        FakeDbConnectionFactory factory = new([batchRows, lineRows], [BatchColumns, LineColumns]);
        DapperPayoutBatchReadRepository repository = new(factory);

        IReadOnlyList<PayoutBatchDto> result = await repository.ListBatchesAsync(status: null, ct);

        Assert.Equal(2, result.Count);
        Assert.Equal(newerBatchId, result[0].Id);
        Assert.Equal(new DateTimeOffset(BuiltAtNewerUtc, TimeSpan.Zero), result[0].BuiltAt);
        Assert.Equal(new DateTimeOffset(ReviewedAtUtc, TimeSpan.Zero), result[0].ReviewedAt);
        PayoutLineDto line = Assert.Single(result[0].Lines);
        Assert.Equal(lineId, line.Id);
        Assert.Equal(vendorId, line.VendorId);
        Assert.Equal("EG38****1234", line.MaskedIban);
        Assert.Equal(50_000L, line.AmountMinorUnits);
        Assert.Equal(journalEntryId, line.LedgerJournalEntryId);
        Assert.Equal(new DateTimeOffset(ProcessedAtUtc, TimeSpan.Zero), line.ProcessedAt);

        Assert.Equal(olderBatchId, result[1].Id);
        Assert.Empty(result[1].Lines);
        Assert.Contains("ORDER BY built_at DESC, id DESC", factory.LastCommandText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WHERE LOWER(status)", factory.LastCommandText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ListBatchesAsync_WithStatusFilter_PassesLowercaseStatusParameter()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeDbConnectionFactory factory = new([[], []], [BatchColumns, LineColumns]);
        DapperPayoutBatchReadRepository repository = new(factory);

        IReadOnlyList<PayoutBatchDto> result = await repository.ListBatchesAsync("  Reviewed  ", ct);

        Assert.Empty(result);
        Assert.Contains("LOWER(status) = @Status", factory.LastCommandText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("reviewed", factory.LastParameters["Status"]);
    }

    [Fact]
    public async Task GetBatchByIdAsync_WhenFoundAndNotFound_ReturnsDtoOrNull()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid batchId = Guid.CreateVersion7();
        Guid lineId = Guid.CreateVersion7();
        DapperPayoutBatchReadRepository foundRepo = new(new FakeDbConnectionFactory(
        [
            [BuildBatchRow(batchId, "batch-single", "EGP", 15_000L, "Built", null, BuiltAtNewerUtc, null, null)],
            [BuildLineRow(lineId, batchId, Guid.CreateVersion7(), Guid.CreateVersion7(), "EG38****9999", 15_000L, "EGP", "line-s-1", "Pending", null, null, null, null)],
        ],
        [BatchColumns, LineColumns]));

        PayoutBatchDto? found = await foundRepo.GetBatchByIdAsync(batchId, ct);
        Assert.NotNull(found);
        Assert.Equal(batchId, found.Id);
        Assert.Equal(new DateTimeOffset(BuiltAtNewerUtc, TimeSpan.Zero), found.BuiltAt);
        Assert.Single(found.Lines);

        DapperPayoutBatchReadRepository missingRepo = new(new FakeDbConnectionFactory([[], []], [BatchColumns, LineColumns]));
        PayoutBatchDto? missing = await missingRepo.GetBatchByIdAsync(Guid.CreateVersion7(), ct);
        Assert.Null(missing);
    }

    [Fact]
    public async Task PayoutBatchEndpoints_EnforceAuth_ReturnJsonArray_FilterByStatus_AndHandle200_400_404()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid batchA = Guid.CreateVersion7();
        Guid batchB = Guid.CreateVersion7();
        FakePayoutBatchReadRepository readRepo = new(
        [
            new PayoutBatchDto(
                batchB,
                "batch-b",
                "EGP",
                80_000L,
                "Reviewed",
                Guid.CreateVersion7(),
                new DateTimeOffset(BuiltAtNewerUtc, TimeSpan.Zero),
                Guid.CreateVersion7(),
                new DateTimeOffset(ReviewedAtUtc, TimeSpan.Zero),
                null,
                null,
                null,
                null,
                []),
            new PayoutBatchDto(
                batchA,
                "batch-a",
                "EGP",
                30_000L,
                "Completed",
                Guid.CreateVersion7(),
                new DateTimeOffset(BuiltAtOlderUtc, TimeSpan.Zero),
                Guid.CreateVersion7(),
                new DateTimeOffset(BuiltAtOlderUtc, TimeSpan.Zero),
                Guid.CreateVersion7(),
                new DateTimeOffset(BuiltAtOlderUtc, TimeSpan.Zero),
                new DateTimeOffset(BuiltAtOlderUtc, TimeSpan.Zero),
                new DateTimeOffset(BuiltAtOlderUtc, TimeSpan.Zero),
                []),
        ]);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddLogging();
        builder.Services.AddAuthentication("Test")
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
        builder.Services.AddPaymentsAuthorization();
        builder.Services.AddSingleton<IPayoutBatchReadRepository>(readRepo);
        builder.Services.AddOrbitDispatcher(o => o.RegisterServicesFromAssemblyContaining<IPayoutBatchReadRepository>());

        await using WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapPaymentsEndpoints();
        await app.StartAsync(ct);

        using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };

        // 401 when unauthenticated
        using (HttpResponseMessage res = await client.GetAsync("/api/v1/payments/payout-batches", ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        // 403 when wrong role
        using (HttpRequestMessage req = CreateAuthRequest("/api/v1/payments/payout-batches", "Buyer"))
        using (HttpResponseMessage res = await client.SendAsync(req, ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        }

        // 200 JSON array directly (not wrapped in an object) for Finance
        using (HttpRequestMessage req = CreateAuthRequest("/api/v1/payments/payout-batches", "Finance"))
        using (HttpResponseMessage res = await client.SendAsync(req, ct))
        {
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            string json = await res.Content.ReadAsStringAsync(ct);
            using JsonDocument doc = JsonDocument.Parse(json);
            Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
            Assert.Equal(2, doc.RootElement.GetArrayLength());
            Assert.Equal(batchB.ToString("D"), doc.RootElement[0].GetProperty("id").GetString());
        }

        // 200 filtered case-insensitively by status
        using (HttpRequestMessage req = CreateAuthRequest("/api/v1/payments/payout-batches?status=reviewed", "Admin"))
        using (HttpResponseMessage res = await client.SendAsync(req, ct))
        {
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            List<PayoutBatchDto>? filtered = await res.Content.ReadFromJsonAsync<List<PayoutBatchDto>>(cancellationToken: ct);
            Assert.NotNull(filtered);
            PayoutBatchDto single = Assert.Single(filtered);
            Assert.Equal(batchB, single.Id);
        }

        // 400 invalid status filter
        using (HttpRequestMessage req = CreateAuthRequest("/api/v1/payments/payout-batches?status=Bogus", "Finance"))
        using (HttpResponseMessage res = await client.SendAsync(req, ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        // 200 GetById
        using (HttpRequestMessage req = CreateAuthRequest($"/api/v1/payments/payout-batches/{batchB:D}", "Finance"))
        using (HttpResponseMessage res = await client.SendAsync(req, ct))
        {
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            PayoutBatchDto? dto = await res.Content.ReadFromJsonAsync<PayoutBatchDto>(cancellationToken: ct);
            Assert.NotNull(dto);
            Assert.Equal(batchB, dto.Id);
            Assert.Equal("Reviewed", dto.Status);
        }

        // 404 GetById when missing
        using (HttpRequestMessage req = CreateAuthRequest($"/api/v1/payments/payout-batches/{Guid.CreateVersion7():D}", "Finance"))
        using (HttpResponseMessage res = await client.SendAsync(req, ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        }

        await app.StopAsync(ct);
    }

    private static HttpRequestMessage CreateAuthRequest(string path, string role)
    {
        HttpRequestMessage req = new(HttpMethod.Get, path);
        req.Headers.Add("X-Test-Role", role);
        return req;
    }

    private static (string Name, object Value)[] BuildBatchRow(
        Guid id,
        string idempotencyKey,
        string currencyCode,
        long totalAmountMinorUnits,
        string status,
        Guid? builtBy,
        DateTime builtAtUtc,
        Guid? reviewedBy,
        DateTime? reviewedAtUtc) =>
    [
        ("Id", id),
        ("IdempotencyKey", idempotencyKey),
        ("CurrencyCode", currencyCode),
        ("TotalAmountMinorUnits", totalAmountMinorUnits),
        ("Status", status),
        ("BuiltBy", builtBy.HasValue ? builtBy.Value : DBNull.Value),
        ("BuiltAt", builtAtUtc),
        ("ReviewedBy", reviewedBy.HasValue ? reviewedBy.Value : DBNull.Value),
        ("ReviewedAt", reviewedAtUtc.HasValue ? reviewedAtUtc.Value : DBNull.Value),
        ("ApprovedBy", DBNull.Value),
        ("ApprovedAt", DBNull.Value),
        ("SendingStartedAt", DBNull.Value),
        ("CompletedAt", DBNull.Value),
    ];

    private static (string Name, object Value)[] BuildLineRow(
        Guid id,
        Guid payoutBatchId,
        Guid vendorId,
        Guid bankAccountId,
        string maskedIban,
        long amountMinorUnits,
        string currencyCode,
        string lineIdempotencyKey,
        string status,
        string? bankTransferReference,
        Guid? ledgerJournalEntryId,
        string? failureReason,
        DateTime? processedAtUtc) =>
    [
        ("Id", id),
        ("PayoutBatchId", payoutBatchId),
        ("VendorId", vendorId),
        ("BankAccountId", bankAccountId),
        ("MaskedIban", maskedIban),
        ("AmountMinorUnits", amountMinorUnits),
        ("CurrencyCode", currencyCode),
        ("LineIdempotencyKey", lineIdempotencyKey),
        ("Status", status),
        ("BankTransferReference", bankTransferReference is null ? DBNull.Value : bankTransferReference),
        ("LedgerJournalEntryId", ledgerJournalEntryId.HasValue ? ledgerJournalEntryId.Value : DBNull.Value),
        ("FailureReason", failureReason is null ? DBNull.Value : failureReason),
        ("ProcessedAt", processedAtUtc.HasValue ? processedAtUtc.Value : DBNull.Value),
    ];

    private sealed class FakePayoutBatchReadRepository(IReadOnlyList<PayoutBatchDto> batches) : IPayoutBatchReadRepository
    {
        public Task<IReadOnlyList<PayoutBatchDto>> ListBatchesAsync(string? status, CancellationToken cancellationToken)
        {
            IEnumerable<PayoutBatchDto> query = batches.OrderByDescending(x => x.BuiltAt).ThenByDescending(x => x.Id);
            if (!string.IsNullOrWhiteSpace(status))
            {
                string trimmed = status.Trim();
                query = query.Where(x => string.Equals(x.Status, trimmed, StringComparison.OrdinalIgnoreCase));
            }

            return Task.FromResult<IReadOnlyList<PayoutBatchDto>>([.. query]);
        }

        public Task<PayoutBatchDto?> GetBatchByIdAsync(Guid batchId, CancellationToken cancellationToken) =>
            Task.FromResult(batches.FirstOrDefault(x => x.Id == batchId));
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Role", out Microsoft.Extensions.Primitives.StringValues roleValues))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            Claim[] claims =
            [
                new Claim("sub", Guid.CreateVersion7().ToString("D")),
                new Claim(ClaimTypes.Role, roleValues.ToString()),
            ];
            ClaimsIdentity identity = new(claims, Scheme.Name);
            AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    private sealed class FakeDbConnectionFactory(
        IReadOnlyList<(string Name, object Value)[][]> resultSets,
        IReadOnlyList<string[]> schemas) : IDbConnectionFactory
    {
        public string LastCommandText { get; set; } = string.Empty;

        public Dictionary<string, object?> LastParameters { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<DbConnection>(new FakeDbConnection(this, resultSets, schemas));

        public ValueTask<DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeDbConnection(
        FakeDbConnectionFactory factory,
        IReadOnlyList<(string Name, object Value)[][]> resultSets,
        IReadOnlyList<string[]> schemas) : DbConnection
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

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => new FakeDbCommand(this, factory, resultSets, schemas);
    }

    private sealed class FakeDbCommand(
        FakeDbConnection connection,
        FakeDbConnectionFactory factory,
        IReadOnlyList<(string Name, object Value)[][]> resultSets,
        IReadOnlyList<string[]> schemas) : DbCommand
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

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            factory.LastCommandText = CommandText;
            factory.LastParameters.Clear();
            foreach (DbParameter parameter in _parameters)
            {
                factory.LastParameters[parameter.ParameterName] = parameter.Value;
            }

            return new FakeDbDataReader(resultSets, schemas);
        }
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

    private sealed class FakeDbDataReader(
        IReadOnlyList<(string Name, object Value)[][]> resultSets,
        IReadOnlyList<string[]> schemas) : DbDataReader
    {
        private int _resultIndex;
        private int _rowIndex = -1;

        private (string Name, object Value)[][] CurrentSet => resultSets[_resultIndex];

        private string[] CurrentSchema => schemas[_resultIndex];

        private (string Name, object Value)[] CurrentRow => CurrentSet[_rowIndex];

        public override object this[int ordinal] => GetValue(ordinal);

        public override object this[string name] => GetValue(GetOrdinal(name));

        public override int Depth => 0;

        public override int FieldCount => _resultIndex < schemas.Count ? CurrentSchema.Length : 0;

        public override bool HasRows => _resultIndex < resultSets.Count && CurrentSet.Length > 0;

        public override bool IsClosed => false;

        public override int RecordsAffected => -1;

        public override bool GetBoolean(int ordinal) => (bool)CurrentRow[ordinal].Value;

        public override byte GetByte(int ordinal) => (byte)CurrentRow[ordinal].Value;

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        public override char GetChar(int ordinal) => (char)CurrentRow[ordinal].Value;

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        public override string GetDataTypeName(int ordinal) => GetFieldType(ordinal).Name;

        public override DateTime GetDateTime(int ordinal) => (DateTime)CurrentRow[ordinal].Value;

        public override decimal GetDecimal(int ordinal) => (decimal)CurrentRow[ordinal].Value;

        public override double GetDouble(int ordinal) => (double)CurrentRow[ordinal].Value;

        public override Type GetFieldType(int ordinal)
        {
            if (_rowIndex >= 0 && _rowIndex < CurrentSet.Length && CurrentRow[ordinal].Value is not (DBNull or null))
            {
                return CurrentRow[ordinal].Value.GetType();
            }

            if (_resultIndex < resultSets.Count)
            {
                foreach ((string Name, object Value)[] row in CurrentSet)
                {
                    if (ordinal < row.Length && row[ordinal].Value is not (DBNull or null))
                    {
                        return row[ordinal].Value.GetType();
                    }
                }
            }

            return typeof(object);
        }

        public override float GetFloat(int ordinal) => (float)CurrentRow[ordinal].Value;

        public override Guid GetGuid(int ordinal) => (Guid)CurrentRow[ordinal].Value;

        public override short GetInt16(int ordinal) => (short)CurrentRow[ordinal].Value;

        public override int GetInt32(int ordinal) => (int)CurrentRow[ordinal].Value;

        public override long GetInt64(int ordinal) => (long)CurrentRow[ordinal].Value;

        public override string GetName(int ordinal) => CurrentSchema[ordinal];

        public override int GetOrdinal(string name)
        {
            for (int i = 0; i < CurrentSchema.Length; i++)
            {
                if (string.Equals(CurrentSchema[i], name, StringComparison.OrdinalIgnoreCase))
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
            _rowIndex = -1;
            return true;
        }

        public override bool Read()
        {
            if (_resultIndex >= resultSets.Count || _rowIndex + 1 >= CurrentSet.Length)
            {
                return false;
            }

            _rowIndex++;
            return true;
        }

        public override IEnumerator GetEnumerator() => throw new NotSupportedException();
    }
}
