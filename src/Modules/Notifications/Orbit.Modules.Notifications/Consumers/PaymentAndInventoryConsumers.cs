using System.Globalization;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Notifications.Rendering;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;

namespace Orbit.Modules.Notifications.Consumers;

internal sealed class OnPaymentFailedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<PaymentFailedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<PaymentFailedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        PaymentFailedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.BuyerId,
            knownEmail: null,
            TemplateKeys.PaymentFailed,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["orderGroupId"] = msg.OrderGroupId.ToString("D"),
                ["reason"] = msg.Reason,
            },
            cancellationToken);
    }
}

internal sealed class OnRefundIssuedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<RefundIssuedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<RefundIssuedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        RefundIssuedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.BuyerId,
            knownEmail: null,
            TemplateKeys.RefundIssued,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["orderGroupId"] = msg.OrderGroupId.ToString("D"),
                ["amount"] = NotificationConsumerDispatcher.FormatMinorUnits(msg.RefundAmountMinorUnits),
                ["currency"] = msg.CurrencyCode,
                ["reason"] = msg.Reason,
            },
            cancellationToken);
    }
}

internal sealed class OnReconciliationDiscrepancyFoundHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<ReconciliationDiscrepancyFoundIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<ReconciliationDiscrepancyFoundIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ReconciliationDiscrepancyFoundIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToTeamAsync(
            context.EventId,
            context.EventType,
            dispatcher.Routing.FinanceUserId,
            dispatcher.Routing.FinanceEmail,
            TemplateKeys.ReconciliationDiscrepancyFound,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["provider"] = msg.ProviderName,
                ["reportDate"] = msg.ReportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["count"] = msg.DiscrepancyCount.ToString(CultureInfo.InvariantCulture),
                ["variance"] = NotificationConsumerDispatcher.FormatMinorUnits(msg.TotalAbsoluteVarianceMinorUnits),
                ["currency"] = msg.CurrencyCode,
            },
            cancellationToken);
    }
}

internal sealed class OnStockLowHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<StockLowIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<StockLowIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        StockLowIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.StoreId,
            TemplateKeys.StockLow,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["skuId"] = msg.SkuId.ToString("D"),
                ["available"] = msg.Available.ToString(CultureInfo.InvariantCulture),
                ["threshold"] = msg.Threshold.ToString(CultureInfo.InvariantCulture),
            },
            cancellationToken);
    }
}
