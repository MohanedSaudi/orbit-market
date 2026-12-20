using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.Placements.BookPlacement;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Infrastructure;
using Orbit.Modules.Ads.Infrastructure.Jobs;
using Orbit.Modules.Ads.Infrastructure.Persistence;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Ads.Application.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class AdsPlacementsIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_ads_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task BookPlacement_PersistsBookingDebitsWalletPublishesOutbox_Enforces23P01AndExpiresViaJob()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset baseTime = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        FakeTimeProvider clock = new(baseTime);
        FakeVendorsApi vendorsApi = new();

        Guid storeA = Guid.CreateVersion7(baseTime);
        Guid storeB = Guid.CreateVersion7(baseTime);
        vendorsApi.MarkActive(storeA);
        vendorsApi.MarkActive(storeB);

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IVendorsApi>(vendorsApi);
        services.AddSingleton<IPaymentsApi, StubPaymentsApi>();
        services.AddAdsModule(_postgres.GetConnectionString());

        await using ServiceProvider provider = services.BuildServiceProvider();

        PlacementSlotId slotId;
        await using (AsyncServiceScope setupScope = provider.CreateAsyncScope())
        {
            AdsDbContext db = setupScope.ServiceProvider.GetRequiredService<AdsDbContext>();
            await db.Database.MigrateAsync(ct);

            PlacementSlot slot = PlacementSlot.Create(
                "homepage_banner",
                "Homepage Banner",
                "بانر الصفحة الرئيسية",
                Money.FromMajorUnits(1000m, Currency.Egp).Value,
                1,
                30,
                clock).Value;
            slotId = slot.Id;
            await db.PlacementSlots.AddAsync(slot, ct);

            AdWallet walletA = AdWallet.Create(storeA, Currency.Egp, null, clock).Value;
            walletA.TopUp(Money.FromMajorUnits(10_000m, Currency.Egp).Value, "seed-a", WalletEntryKind.TopUp, clock);
            walletA.ClearDomainEvents();
            await db.AdWallets.AddAsync(walletA, ct);

            AdWallet walletB = AdWallet.Create(storeB, Currency.Egp, null, clock).Value;
            walletB.TopUp(Money.FromMajorUnits(10_000m, Currency.Egp).Value, "seed-b", WalletEntryKind.TopUp, clock);
            walletB.ClearDomainEvents();
            await db.AdWallets.AddAsync(walletB, ct);

            await db.SaveChangesAsync(ct);
        }

        // 1. Store A books homepage_banner for 7 days => succeeds, debits 7000 EGP, writes PlacementBooked outbox row
        DateTimeOffset startsAt = baseTime.AddDays(1);
        DateTimeOffset endsAt = baseTime.AddDays(8);
        await using (AsyncServiceScope scopeA = provider.CreateAsyncScope())
        {
            IDispatcher dispatcher = scopeA.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<BookPlacementResult> bookA = await dispatcher.SendAsync(
                new BookPlacementCommand(slotId.Value, storeA, startsAt, endsAt, "https://cdn.orbit.example/a.webp", "k-a"),
                ct);

            Assert.True(bookA.IsSuccess);
            Assert.Equal(700_000L, bookA.Value.TotalFeeMinorUnits);
            Assert.Equal(300_000L, bookA.Value.WalletBalanceAfterMinorUnits);
        }

        await using (NpgsqlConnection conn = new(_postgres.GetConnectionString()))
        {
            await conn.OpenAsync(ct);
            int bookedOutboxCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type",
                new { Type = AdsEventTypes.PlacementBooked });
            Assert.Equal(1, bookedOutboxCount);
        }

        // 2. Store B attempts overlapping booking bypassing SlotCalendar to prove PostgreSQL 23P01 exclusion => 409 + zero debit
        await using (AsyncServiceScope raceScope = provider.CreateAsyncScope())
        {
            AdsDbContext db = raceScope.ServiceProvider.GetRequiredService<AdsDbContext>();
            IAdsUnitOfWork uow = raceScope.ServiceProvider.GetRequiredService<IAdsUnitOfWork>();
            IAdWalletRepository walletRepo = raceScope.ServiceProvider.GetRequiredService<IAdWalletRepository>();
            IPlacementBookingRepository bookingRepo = raceScope.ServiceProvider.GetRequiredService<IPlacementBookingRepository>();

            await using var tx = await uow.BeginTransactionAsync(ct);
            PlacementSlot slot = (await bookingRepo.GetSlotByIdAsync(slotId, ct))!;
            AdWallet walletB = (await walletRepo.GetByStoreIdAsync(storeB, ct))!;

            // Empty SlotCalendar simulates concurrent race that slipped past in-memory check
            PlacementBooking competing = PlacementBooking.Book(
                slot,
                storeB,
                DateRange.Create(startsAt.AddDays(2), endsAt.AddDays(2)).Value,
                null,
                new SlotCalendar(slotId, []),
                clock).Value;
            walletB.Debit(competing.TotalFee, "race-debit", WalletEntryKind.PlacementBookingFee, clock);
            await bookingRepo.AddBookingAsync(competing, ct);

            Result flush = await uow.FlushChangesAsync(ct);
            Assert.True(flush.IsFailure);
            Assert.Equal(BookingErrors.SlotConflict, flush.Error);
            Assert.Equal(ErrorType.Conflict, flush.Error.Type);
            // tx disposes without CommitAsync => rollback preserves Store B's wallet balance
        }

        await using (AsyncServiceScope verifyWalletScope = provider.CreateAsyncScope())
        {
            IAdWalletRepository walletRepo = verifyWalletScope.ServiceProvider.GetRequiredService<IAdWalletRepository>();
            AdWallet walletB = (await walletRepo.GetByStoreIdAsync(storeB, ct))!;
            Assert.Equal(Money.FromMajorUnits(10_000m, Currency.Egp).Value, walletB.Balance);
        }

        // 3. Advance clock past EndsAt and run ExpirePlacementsJob => expires booking and writes PlacementExpired outbox row
        clock.SetUtcNow(endsAt.AddMinutes(1));
        ExpirePlacementsJob job = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ExpirePlacementsOptions { BatchSize = 10, MaxBatchesPerRun = 5 },
            NullLogger<ExpirePlacementsJob>.Instance);

        ExpirePlacementsJobResult jobResult = await job.ExecuteAsync(ct);
        Assert.Equal(1, jobResult.TotalExpired);

        await using (NpgsqlConnection conn = new(_postgres.GetConnectionString()))
        {
            await conn.OpenAsync(ct);
            string status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM ads.placement_bookings WHERE store_id = @StoreId",
                new { StoreId = storeA }) ?? string.Empty;
            Assert.Equal("Expired", status);

            int expiredOutboxCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type",
                new { Type = AdsEventTypes.PlacementExpired });
            Assert.Equal(1, expiredOutboxCount);
        }
    }

    private sealed class StubPaymentsApi : IPaymentsApi
    {
        public Task<InitiatePaymentResultDto> InitiatePaymentAsync(InitiatePaymentRequestDto request, CancellationToken cancellationToken) =>
            Task.FromResult(new InitiatePaymentResultDto(true, Guid.CreateVersion7(), "Capture", "tok", null, null, null));

        public Task<PaymentOperationResultDto> CapturePaymentAsync(CapturePaymentRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PaymentOperationResultDto> VoidAuthorizationAsync(VoidAuthorizationRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PaymentOperationResultDto> RefundPaymentAsync(RefundPaymentRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PaymentIntentDto?> GetPaymentIntentAsync(Guid paymentIntentId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<VendorBalanceDto?> GetVendorBalanceAsync(Guid vendorId, string currencyCode, CancellationToken cancellationToken) =>
            Task.FromResult<VendorBalanceDto?>(new VendorBalanceDto(vendorId, currencyCode, 1_000_000L, 0L, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)));

        public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
