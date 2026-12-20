using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.Placements.BookPlacement;
using Orbit.Modules.Ads.Application.Placements.CancelPlacement;
using Orbit.Modules.Ads.Application.Placements.ExpirePlacements;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Placements.Events;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Infrastructure.Jobs;

namespace Orbit.Modules.Ads.Application.Tests.Placements;

public sealed class PlacementUseCaseTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private static PlacementSlot CreateHomepageBannerSlot(TimeProvider clock) =>
        PlacementSlot.Create(
            "homepage_banner",
            "Homepage Banner",
            "بانر الصفحة الرئيسية",
            Money.FromMajorUnits(1000m, Currency.Egp).Value,
            minDurationDays: 1,
            maxDurationDays: 30,
            clock).Value;

    private static AdWallet CreateFundedWallet(Guid storeId, decimal amountMajorUnits, TimeProvider clock)
    {
        AdWallet wallet = AdWallet.Create(storeId, Currency.Egp, null, clock).Value;
        wallet.TopUp(Money.FromMajorUnits(amountMajorUnits, Currency.Egp).Value, "seed-topup", WalletEntryKind.TopUp, clock);
        wallet.ClearDomainEvents();
        return wallet;
    }

    [Fact]
    public async Task BookPlacement_WhenSlotAvailableAndWalletFunded_ReservesDebitsAndRaisesEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPlacementBookingRepository bookingRepo = new();
        InMemoryAdWalletRepository walletRepo = new();
        FakeAdsUnitOfWork unitOfWork = new();
        FakeVendorsApi vendorsApi = new();

        Guid storeId = Guid.CreateVersion7();
        vendorsApi.MarkActive(storeId);
        PlacementSlot slot = CreateHomepageBannerSlot(clock);
        await bookingRepo.AddSlotAsync(slot, ct);
        AdWallet wallet = CreateFundedWallet(storeId, 10_000m, clock);
        await walletRepo.AddAsync(wallet, ct);

        BookPlacementCommandHandler handler = new(
            vendorsApi,
            bookingRepo,
            walletRepo,
            unitOfWork,
            clock,
            NullLogger<BookPlacementCommandHandler>.Instance);

        BookPlacementCommand command = new(
            slot.Id.Value,
            storeId,
            BaseTime.AddDays(1),
            BaseTime.AddDays(8),
            "https://cdn.orbit.example/banner.webp",
            "idem-book-1");

        Result<BookPlacementResult> result = await handler.HandleAsync(command, ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(700_000L, result.Value.TotalFeeMinorUnits); // 7 * 1000 EGP
        Assert.Equal(300_000L, result.Value.WalletBalanceAfterMinorUnits);
        Assert.Equal(Money.FromMajorUnits(3000m, Currency.Egp).Value, wallet.Balance);
        Assert.Equal(1, unitOfWork.FlushCalls);

        PlacementBooking saved = Assert.Single(bookingRepo.Bookings);
        Assert.Single(saved.DomainEvents.OfType<PlacementBookedDomainEvent>());
    }

    [Fact]
    public async Task BookPlacement_WhenSlotAlreadyBooked_Returns409SlotConflictAndDoesNotDebitWallet()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPlacementBookingRepository bookingRepo = new();
        InMemoryAdWalletRepository walletRepo = new();
        FakeAdsUnitOfWork unitOfWork = new();
        FakeVendorsApi vendorsApi = new();

        Guid firstStore = Guid.CreateVersion7();
        Guid secondStore = Guid.CreateVersion7();
        vendorsApi.MarkActive(firstStore);
        vendorsApi.MarkActive(secondStore);

        PlacementSlot slot = CreateHomepageBannerSlot(clock);
        await bookingRepo.AddSlotAsync(slot, ct);
        await walletRepo.AddAsync(CreateFundedWallet(firstStore, 10_000m, clock), ct);
        AdWallet secondWallet = CreateFundedWallet(secondStore, 10_000m, clock);
        await walletRepo.AddAsync(secondWallet, ct);

        BookPlacementCommandHandler handler = new(
            vendorsApi,
            bookingRepo,
            walletRepo,
            unitOfWork,
            clock,
            NullLogger<BookPlacementCommandHandler>.Instance);

        Result<BookPlacementResult> first = await handler.HandleAsync(
            new BookPlacementCommand(slot.Id.Value, firstStore, BaseTime.AddDays(1), BaseTime.AddDays(8), null, "idem-1"),
            ct);
        Assert.True(first.IsSuccess);

        Result<BookPlacementResult> second = await handler.HandleAsync(
            new BookPlacementCommand(slot.Id.Value, secondStore, BaseTime.AddDays(3), BaseTime.AddDays(10), null, "idem-2"),
            ct);

        Assert.True(second.IsFailure);
        Assert.Equal(BookingErrors.SlotConflict, second.Error);
        Assert.Equal(ErrorType.Conflict, second.Error.Type);
        Assert.Equal(Money.FromMajorUnits(10_000m, Currency.Egp).Value, secondWallet.Balance);
    }

    [Fact]
    public async Task BookPlacement_WhenDbExclusionConstraintFiresOnFlush_Returns409SlotConflict()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPlacementBookingRepository bookingRepo = new();
        InMemoryAdWalletRepository walletRepo = new();
        FakeAdsUnitOfWork unitOfWork = new()
        {
            OnFlushAsync = _ => Task.FromResult<Result>(BookingErrors.SlotConflict),
        };
        FakeVendorsApi vendorsApi = new();

        Guid storeId = Guid.CreateVersion7();
        vendorsApi.MarkActive(storeId);
        PlacementSlot slot = CreateHomepageBannerSlot(clock);
        await bookingRepo.AddSlotAsync(slot, ct);
        await walletRepo.AddAsync(CreateFundedWallet(storeId, 10_000m, clock), ct);

        BookPlacementCommandHandler handler = new(
            vendorsApi,
            bookingRepo,
            walletRepo,
            unitOfWork,
            clock,
            NullLogger<BookPlacementCommandHandler>.Instance);

        Result<BookPlacementResult> result = await handler.HandleAsync(
            new BookPlacementCommand(slot.Id.Value, storeId, BaseTime.AddDays(1), BaseTime.AddDays(8), null, "idem-race"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(BookingErrors.SlotConflict, result.Error);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
    }

    [Fact]
    public async Task BookPlacement_WhenWalletInsufficient_ReturnsInsufficientBalance()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPlacementBookingRepository bookingRepo = new();
        InMemoryAdWalletRepository walletRepo = new();
        FakeAdsUnitOfWork unitOfWork = new();
        FakeVendorsApi vendorsApi = new();

        Guid storeId = Guid.CreateVersion7();
        vendorsApi.MarkActive(storeId);
        PlacementSlot slot = CreateHomepageBannerSlot(clock);
        await bookingRepo.AddSlotAsync(slot, ct);
        await walletRepo.AddAsync(CreateFundedWallet(storeId, 500m, clock), ct);

        BookPlacementCommandHandler handler = new(
            vendorsApi,
            bookingRepo,
            walletRepo,
            unitOfWork,
            clock,
            NullLogger<BookPlacementCommandHandler>.Instance);

        Result<BookPlacementResult> result = await handler.HandleAsync(
            new BookPlacementCommand(slot.Id.Value, storeId, BaseTime.AddDays(1), BaseTime.AddDays(8), null, "idem-poor"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(WalletErrors.InsufficientBalance, result.Error);
        Assert.Empty(bookingRepo.Bookings);
    }

    [Fact]
    public async Task CancelPlacement_ByPlatformMidPeriod_CreditsProRataRefundToWallet()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPlacementBookingRepository bookingRepo = new();
        InMemoryAdWalletRepository walletRepo = new();
        FakeAdsUnitOfWork unitOfWork = new();

        Guid storeId = Guid.CreateVersion7();
        PlacementSlot slot = CreateHomepageBannerSlot(clock);
        DateRange period = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        PlacementBooking booking = PlacementBooking.Book(slot, storeId, period, null, new SlotCalendar(slot.Id, []), clock).Value;
        await bookingRepo.AddBookingAsync(booking, ct);

        AdWallet wallet = CreateFundedWallet(storeId, 1000m, clock);
        await walletRepo.AddAsync(wallet, ct);

        // Advance to 3 days into the 7-day booking (4 days remaining => 4000 EGP refund)
        clock.SetUtcNow(period.Start.AddDays(3));

        CancelPlacementCommandHandler handler = new(
            bookingRepo,
            walletRepo,
            unitOfWork,
            clock,
            NullLogger<CancelPlacementCommandHandler>.Instance);

        Result<CancelPlacementResult> result = await handler.HandleAsync(
            new CancelPlacementCommand(booking.Id.Value, Guid.Empty, CancelledByPlatform: true, Reason: "Policy override"),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(400_000L, result.Value.RefundMinorUnits);
        Assert.Equal(PlacementBookingStatus.Cancelled, booking.Status);
        Assert.Equal(Money.FromMajorUnits(5000m, Currency.Egp).Value, wallet.Balance);
        Assert.Contains(wallet.Entries, e => e.Kind == WalletEntryKind.PlacementRefund && e.Amount.MinorUnits == 400_000L);
    }

    [Fact]
    public async Task CancelPlacement_ByVendorForAnotherStore_ReturnsForbidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPlacementBookingRepository bookingRepo = new();
        InMemoryAdWalletRepository walletRepo = new();
        FakeAdsUnitOfWork unitOfWork = new();

        Guid ownerStoreId = Guid.CreateVersion7();
        Guid otherStoreId = Guid.CreateVersion7();
        PlacementSlot slot = CreateHomepageBannerSlot(clock);
        DateRange period = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        PlacementBooking booking = PlacementBooking.Book(slot, ownerStoreId, period, null, new SlotCalendar(slot.Id, []), clock).Value;
        await bookingRepo.AddBookingAsync(booking, ct);

        CancelPlacementCommandHandler handler = new(
            bookingRepo,
            walletRepo,
            unitOfWork,
            clock,
            NullLogger<CancelPlacementCommandHandler>.Instance);

        Result<CancelPlacementResult> result = await handler.HandleAsync(
            new CancelPlacementCommand(booking.Id.Value, otherStoreId, CancelledByPlatform: false, Reason: null),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(BookingErrors.Forbidden, result.Error);
        Assert.Equal(PlacementBookingStatus.Booked, booking.Status);
    }

    [Fact]
    public async Task CancelPlacement_ByVendor_CancelsWithoutRefund()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPlacementBookingRepository bookingRepo = new();
        InMemoryAdWalletRepository walletRepo = new();
        FakeAdsUnitOfWork unitOfWork = new();

        Guid storeId = Guid.CreateVersion7();
        PlacementSlot slot = CreateHomepageBannerSlot(clock);
        DateRange period = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        PlacementBooking booking = PlacementBooking.Book(slot, storeId, period, null, new SlotCalendar(slot.Id, []), clock).Value;
        await bookingRepo.AddBookingAsync(booking, ct);
        AdWallet wallet = CreateFundedWallet(storeId, 1000m, clock);
        await walletRepo.AddAsync(wallet, ct);

        CancelPlacementCommandHandler handler = new(
            bookingRepo,
            walletRepo,
            unitOfWork,
            clock,
            NullLogger<CancelPlacementCommandHandler>.Instance);

        Result<CancelPlacementResult> result = await handler.HandleAsync(
            new CancelPlacementCommand(booking.Id.Value, storeId, CancelledByPlatform: false, Reason: "Changed mind"),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(0L, result.Value.RefundMinorUnits);
        Assert.Equal(PlacementBookingStatus.Cancelled, booking.Status);
        Assert.Equal(Money.FromMajorUnits(1000m, Currency.Egp).Value, wallet.Balance);
    }

    [Fact]
    public async Task ExpirePlacementsJob_DrainsExpiredBookingsInBoundedBatchesAndSkipsUnexpired()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        PlacementSlot slot = CreateHomepageBannerSlot(clock);

        PlacementBooking expired1 = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(3)).Value,
            null,
            new SlotCalendar(slot.Id, []),
            clock).Value;
        PlacementBooking expired2 = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            DateRange.Create(BaseTime.AddDays(3), BaseTime.AddDays(5)).Value,
            null,
            new SlotCalendar(slot.Id, [expired1]),
            clock).Value;
        PlacementBooking future = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            DateRange.Create(BaseTime.AddDays(10), BaseTime.AddDays(17)).Value,
            null,
            new SlotCalendar(slot.Id, [expired1, expired2]),
            clock).Value;

        expired1.ClearDomainEvents();
        expired2.ClearDomainEvents();
        future.ClearDomainEvents();

        clock.SetUtcNow(BaseTime.AddDays(6));

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddScoped<IAdsUnitOfWork, FakeAdsUnitOfWork>();
        services.AddModuleUnitOfWork<IAdsUnitOfWork, IAdsUnitOfWork>();
        services.AddScoped<IExpiredPlacementBatchClaimer>(_ =>
            new FakeExpiredPlacementBatchClaimer([expired1, expired2, future]));
        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IAdsUnitOfWork>());

        await using ServiceProvider provider = services.BuildServiceProvider();
        ExpirePlacementsJob job = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ExpirePlacementsOptions { BatchSize = 1, MaxBatchesPerRun = 10 },
            NullLogger<ExpirePlacementsJob>.Instance);

        ExpirePlacementsJobResult jobResult = await job.ExecuteAsync(ct);

        Assert.Equal(2, jobResult.TotalExpired);
        Assert.Equal(3, jobResult.BatchesExecuted); // batch1=1, batch2=1, batch3=0 (< BatchSize => stop)
        Assert.Equal(PlacementBookingStatus.Expired, expired1.Status);
        Assert.Equal(PlacementBookingStatus.Expired, expired2.Status);
        Assert.Equal(PlacementBookingStatus.Booked, future.Status);
        Assert.Single(expired1.DomainEvents.OfType<PlacementExpiredDomainEvent>());
        Assert.Single(expired2.DomainEvents.OfType<PlacementExpiredDomainEvent>());
        Assert.Empty(future.DomainEvents);
    }
}
