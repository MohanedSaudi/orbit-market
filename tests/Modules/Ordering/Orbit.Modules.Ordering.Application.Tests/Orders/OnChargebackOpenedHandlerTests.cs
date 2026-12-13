using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ordering.Application.IntegrationEventHandlers;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;

using Xunit;

namespace Orbit.Modules.Ordering.Application.Tests.Orders;

public sealed class OnChargebackOpenedHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 16, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task ChargebackOpened_FlagsSubOrderForReview_AndSurvivesVendorReinstatementClear()
    {
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        SubOrder subOrder = OrderOperationsHandlerTests.CreatePlacedSubOrder(buyerId, storeId, _clock, "SKU-CB-1");
        Assert.True(subOrder.Confirm(_clock).IsSuccess);
        Assert.True(subOrder.Pack(_clock).IsSuccess);
        Assert.True(subOrder.MarkShipped(Guid.CreateVersion7(), _clock).IsSuccess);
        Assert.True(subOrder.MarkDelivered(_clock).IsSuccess);

        FakeSubOrderRepository subOrderRepo = new();
        subOrderRepo.Items.Add(subOrder);

        OnChargebackOpenedHandler handler = new(
            subOrderRepo,
            _clock,
            NullLogger<OnChargebackOpenedHandler>.Instance);

        Guid chargebackId = Guid.CreateVersion7();
        ChargebackOpenedIntegrationEvent ev = new(
            EventId: Guid.CreateVersion7(),
            OccurredAt: _clock.GetUtcNow(),
            ChargebackId: chargebackId,
            PaymentIntentId: Guid.CreateVersion7(),
            OrderGroupId: subOrder.OrderGroupId.Value,
            SubOrderId: subOrder.Id.Value,
            VendorId: storeId,
            DisputedAmountMinorUnits: 25_000,
            CurrencyCode: "EGP",
            ProviderName: "paymob",
            ProviderDisputeId: "disp-9001",
            ReasonCode: "fraudulent",
            Reason: "Cardholder claims unauthorized transaction");

        await handler.HandleAsync(CreateContext(ev), CancellationToken.None);

        Assert.True(subOrder.IsFlaggedForReview);
        Assert.NotNull(subOrder.ReviewFlagReason);
        Assert.StartsWith(OnChargebackOpenedHandler.ChargebackFlagPrefix, subOrder.ReviewFlagReason, StringComparison.Ordinal);
        Assert.Contains(chargebackId.ToString("D"), subOrder.ReviewFlagReason, StringComparison.Ordinal);
        Assert.Contains("fraudulent", subOrder.ReviewFlagReason, StringComparison.Ordinal);
        Assert.Equal(_clock.GetUtcNow(), subOrder.ReviewFlaggedAt);

        // VendorReinstated must never clear an active chargeback review flag.
        Assert.False(subOrder.ClearVendorSuspensionReviewFlag(_clock));
        Assert.True(subOrder.IsFlaggedForReview);

        // Redelivery is idempotent.
        await handler.HandleAsync(CreateContext(ev), CancellationToken.None);
        Assert.True(subOrder.IsFlaggedForReview);
    }

    [Fact]
    public async Task ChargebackOpened_ForUnknownSubOrder_IgnoresIdempotently()
    {
        OnChargebackOpenedHandler handler = new(
            new FakeSubOrderRepository(),
            _clock,
            NullLogger<OnChargebackOpenedHandler>.Instance);

        ChargebackOpenedIntegrationEvent ev = new(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            10_000,
            "EGP",
            "paymob",
            "disp-unknown",
            "fraudulent",
            "Unknown order");

        await handler.HandleAsync(CreateContext(ev), CancellationToken.None);
    }

    [Fact]
    public async Task ChargebackOpened_WithEmptyIdentifiers_ThrowsNonRetryableException()
    {
        OnChargebackOpenedHandler handler = new(
            new FakeSubOrderRepository(),
            _clock,
            NullLogger<OnChargebackOpenedHandler>.Instance);

        ChargebackOpenedIntegrationEvent ev = new(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            Guid.Empty,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.Empty,
            Guid.CreateVersion7(),
            10_000,
            "EGP",
            "paymob",
            "disp-bad",
            "fraudulent",
            "Missing ids");

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(
            () => handler.HandleAsync(CreateContext(ev), CancellationToken.None));
    }

    private static ConsumeContext<ChargebackOpenedIntegrationEvent> CreateContext(ChargebackOpenedIntegrationEvent ev) =>
        new(
            Message: ev,
            EventId: ev.EventId,
            EventType: PaymentsEventTypes.ChargebackOpened,
            Version: 1,
            OccurredAt: ev.OccurredAt,
            AggregateId: ev.ChargebackId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);
}
