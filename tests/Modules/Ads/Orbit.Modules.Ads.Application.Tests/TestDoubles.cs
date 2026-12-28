using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Tests;

internal sealed class InMemoryAdWalletRepository : IAdWalletRepository
{
    private readonly List<AdWallet> _wallets = [];

    public IReadOnlyList<AdWallet> Wallets => _wallets;

    public Task<AdWallet?> GetByIdAsync(AdWalletId id, CancellationToken cancellationToken) =>
        Task.FromResult(_wallets.FirstOrDefault(w => w.Id == id));

    public Task<AdWallet?> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult(_wallets.FirstOrDefault(w => w.StoreId == storeId));

    public Task AddAsync(AdWallet wallet, CancellationToken cancellationToken)
    {
        _wallets.Add(wallet);
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryPlacementBookingRepository : IPlacementBookingRepository
{
    private readonly List<PlacementSlot> _slots = [];
    private readonly List<PlacementBooking> _bookings = [];

    public IReadOnlyList<PlacementBooking> Bookings => _bookings;

    public Task<PlacementSlot?> GetSlotByIdAsync(PlacementSlotId slotId, CancellationToken cancellationToken) =>
        Task.FromResult(_slots.FirstOrDefault(s => s.Id == slotId));

    public Task<PlacementSlot?> GetSlotByIdForUpdateAsync(PlacementSlotId slotId, CancellationToken cancellationToken) =>
        GetSlotByIdAsync(slotId, cancellationToken);

    public Task<PlacementSlot?> GetSlotByCodeAsync(string code, CancellationToken cancellationToken) =>
        Task.FromResult(_slots.FirstOrDefault(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase)));

    public Task<PlacementBooking?> GetBookingByIdAsync(PlacementBookingId bookingId, CancellationToken cancellationToken) =>
        Task.FromResult(_bookings.FirstOrDefault(b => b.Id == bookingId));

    public Task<IReadOnlyList<PlacementBooking>> GetActiveBookingsForSlotAsync(
        PlacementSlotId slotId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PlacementBooking> active =
        [
            .. _bookings.Where(b => b.SlotId == slotId && b.Status != PlacementBookingStatus.Cancelled),
        ];
        return Task.FromResult(active);
    }

    public Task AddSlotAsync(PlacementSlot slot, CancellationToken cancellationToken)
    {
        _slots.Add(slot);
        return Task.CompletedTask;
    }

    public Task AddBookingAsync(PlacementBooking booking, CancellationToken cancellationToken)
    {
        _bookings.Add(booking);
        return Task.CompletedTask;
    }
}

internal sealed class FakeAdsUnitOfWork : IAdsUnitOfWork
{
    public Func<CancellationToken, Task<Result>>? OnFlushAsync { get; set; }

    public int FlushCalls { get; private set; }

    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IUnitOfWorkTransaction>(new NoOpTransaction());

    public async Task<Result> FlushChangesAsync(CancellationToken cancellationToken)
    {
        FlushCalls++;
        return OnFlushAsync is not null
            ? await OnFlushAsync(cancellationToken).ConfigureAwait(false)
            : Result.Success();
    }

    private sealed class NoOpTransaction : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal sealed class FakeVendorsApi : IVendorsApi
{
    private readonly HashSet<Guid> _activeStores = [];

    public void MarkActive(Guid storeId) => _activeStores.Add(storeId);

    public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult<StoreDto?>(null);

    public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult(_activeStores.Contains(storeId));

    public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(_activeStores.Contains(storeId));
}

internal sealed class FakeAdTopUpPaymentGateway : IAdTopUpPaymentGateway
{
    public Func<Guid, Guid, Money, string, string, Result<AdTopUpInitiationResult>>? Handler { get; set; }

    public Task<Result<AdTopUpInitiationResult>> InitiateTopUpAsync(
        Guid topUpId,
        Guid storeId,
        Money amount,
        string paymentMethod,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (Handler is not null)
        {
            return Task.FromResult(Handler(topUpId, storeId, amount, paymentMethod, idempotencyKey));
        }

        return Task.FromResult(Result.Success(new AdTopUpInitiationResult(
            topUpId,
            Guid.CreateVersion7(),
            "client-secret-token",
            "https://pay.orbit.example/3ds")));
    }
}

internal sealed class FakeSalesBalanceTransferGateway : ISalesBalanceTransferGateway
{
    public Func<Guid, Money, string, Result<SalesBalanceTransferResult>>? Handler { get; set; }

    public Task<Result<SalesBalanceTransferResult>> TransferToAdWalletAsync(
        Guid storeId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (Handler is not null)
        {
            return Task.FromResult(Handler(storeId, amount, idempotencyKey));
        }

        return Task.FromResult(Result.Success(new SalesBalanceTransferResult($"sales-transfer:{idempotencyKey}")));
    }
}

internal sealed class FakeExpiredPlacementBatchClaimer(IReadOnlyList<PlacementBooking> bookings) : IExpiredPlacementBatchClaimer
{
    public Task<IReadOnlyList<PlacementBooking>> ClaimExpiredBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PlacementBooking> eligible =
        [
            .. bookings
                .Where(b => b.Status is PlacementBookingStatus.Booked or PlacementBookingStatus.Active
                    && b.Period.End <= asOfUtc)
                .OrderBy(b => b.Period.End)
                .Take(batchSize),
        ];
        return Task.FromResult(eligible);
    }
}

internal sealed class InMemoryCampaignRepository : ICampaignRepository
{
    private readonly List<Campaign> _campaigns = [];

    public IReadOnlyList<Campaign> Campaigns => _campaigns;

    public Task<Campaign?> GetByIdAsync(CampaignId id, CancellationToken cancellationToken) =>
        Task.FromResult(_campaigns.FirstOrDefault(c => c.Id == id));

    public Task<IReadOnlyList<Campaign>> GetActiveByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Campaign>>(
        [
            .. _campaigns.Where(c => c.StoreId == storeId
                && (c.Status == CampaignStatus.Active || c.Status == CampaignStatus.BudgetExhausted)),
        ]);

    public Task<IReadOnlyList<Campaign>> GetActiveTargetingProductAsync(
        Guid storeId,
        Guid productId,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Campaign>>(
        [
            .. _campaigns.Where(c => c.StoreId == storeId
                && (c.Status == CampaignStatus.Active || c.Status == CampaignStatus.BudgetExhausted)
                && c.Targeting.ProductIds.Contains(productId)),
        ]);

    public Task AddAsync(Campaign campaign, CancellationToken cancellationToken)
    {
        _campaigns.Add(campaign);
        return Task.CompletedTask;
    }
}

internal sealed class FakeAdsReadStore : IAdsReadStore
{
    public IReadOnlyList<AuctionCandidateRecord> AuctionCandidates { get; set; } = [];

    public IReadOnlyList<PlacementBookingDto> ActivePlacements { get; set; } = [];

    public IReadOnlyList<PlacementSlotDto> PlacementSlots { get; set; } = [];

    public IReadOnlyList<PlacementBookingDto> CalendarBookings { get; set; } = [];

    public AdWalletDto? Wallet { get; set; }

    public IReadOnlyList<WalletEntryDto> WalletEntries { get; set; } = [];

    public CampaignDto? Campaign { get; set; }

    public IReadOnlyList<CampaignPerformanceDto> StoreCampaigns { get; set; } = [];

    public int AuctionQueries { get; private set; }

    public string? LastSlotCode { get; private set; }

    public bool? LastActiveOnly { get; private set; }

    public Task<IReadOnlyList<AuctionCandidateRecord>> GetActiveAuctionCandidatesAsync(
        string? query,
        Guid? categoryId,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        AuctionQueries++;
        return Task.FromResult(AuctionCandidates);
    }

    public Task<IReadOnlyList<PlacementBookingDto>> GetActivePlacementsAsync(
        string slotCode,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        LastSlotCode = slotCode;
        return Task.FromResult(ActivePlacements);
    }

    public Task<IReadOnlyList<PlacementSlotDto>> GetPlacementSlotsAsync(
        bool activeOnly,
        CancellationToken cancellationToken)
    {
        LastActiveOnly = activeOnly;
        return Task.FromResult(PlacementSlots);
    }

    public Task<IReadOnlyList<PlacementBookingDto>> GetPlacementCalendarAsync(
        Guid slotId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken) =>
        Task.FromResult(CalendarBookings);

    public Task<AdWalletDto?> GetWalletByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult(Wallet);

    public Task<IReadOnlyList<WalletEntryDto>> GetRecentWalletEntriesAsync(
        Guid walletId,
        int limit,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WalletEntryDto>>([.. WalletEntries.Take(limit)]);

    public Task<CampaignDto?> GetCampaignByIdAsync(Guid campaignId, CancellationToken cancellationToken) =>
        Task.FromResult(Campaign);

    public Task<IReadOnlyList<CampaignPerformanceDto>> GetStoreCampaignsAsync(
        Guid storeId,
        CancellationToken cancellationToken) =>
        Task.FromResult(StoreCampaigns);
}
