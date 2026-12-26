using System.Globalization;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Notifications.Rendering;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;

namespace Orbit.Modules.Notifications.Consumers;

internal sealed class OnAdWalletLowHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<AdWalletLowIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<AdWalletLowIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        AdWalletLowIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.StoreId,
            TemplateKeys.AdWalletLow,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["walletId"] = msg.WalletId.ToString("D"),
                ["balance"] = NotificationConsumerDispatcher.FormatMinorUnits(msg.BalanceMinorUnits),
                ["threshold"] = NotificationConsumerDispatcher.FormatMinorUnits(msg.ThresholdMinorUnits),
                ["currency"] = msg.CurrencyCode,
            },
            cancellationToken);
    }
}

internal sealed class OnCampaignBudgetExhaustedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<CampaignBudgetExhaustedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<CampaignBudgetExhaustedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        CampaignBudgetExhaustedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.StoreId,
            TemplateKeys.CampaignBudgetExhausted,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["campaignId"] = msg.CampaignId.ToString("D"),
                ["budgetDate"] = msg.BudgetDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["dailyLimit"] = NotificationConsumerDispatcher.FormatMinorUnits(msg.DailyLimitMinorUnits),
                ["currency"] = msg.CurrencyCode,
            },
            cancellationToken);
    }
}

internal sealed class OnCouponExhaustedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<CouponExhaustedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<CouponExhaustedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        CouponExhaustedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.StoreId,
            TemplateKeys.CouponExhausted,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["couponCode"] = msg.CouponCode,
                ["globalCap"] = msg.GlobalCap.ToString(CultureInfo.InvariantCulture),
                ["usedCount"] = msg.UsedCount.ToString(CultureInfo.InvariantCulture),
            },
            cancellationToken);
    }
}
