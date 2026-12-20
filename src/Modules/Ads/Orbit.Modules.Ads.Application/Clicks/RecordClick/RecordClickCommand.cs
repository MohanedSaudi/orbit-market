using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Ads.Application.Clicks.RecordClick;

internal sealed record RecordClickCommand(
    string ClickToken,
    string SessionId,
    string? UserAgent,
    string? IpHash) : ICommand<RecordClickResult>;

internal sealed record RecordClickResult(
    Guid ClickId,
    Guid CampaignId,
    Guid StoreId,
    Guid ProductId,
    bool Charged,
    string Validity,
    string? InvalidReason,
    long ChargedAmountMinorUnits,
    string CurrencyCode,
    long? WalletBalanceAfterMinorUnits);
