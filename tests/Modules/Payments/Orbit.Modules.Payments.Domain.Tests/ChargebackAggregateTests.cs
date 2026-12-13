using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Disputes.Events;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Domain.Tests;

public sealed class ChargebackAggregateTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private static Money Egp(long piastres) => Money.FromMinorUnits(piastres, Currency.Egp).Value;

    private static ProviderReference PaymobDispute(string disputeId = "disp-001") =>
        ProviderReference.Create("Paymob", disputeId).Value;

    [Fact]
    public void Open_WithValidInputs_CreatesOpenChargebackAndRaisesDomainEvent()
    {
        FakeTimeProvider clock = new(BaseUtc);
        PaymentIntentId paymentIntentId = PaymentIntentId.New(clock);
        Guid orderGroupId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        DateTimeOffset dueAt = BaseUtc.AddDays(7);

        Result<Chargeback> result = Chargeback.Open(
            paymentIntentId,
            orderGroupId,
            subOrderId,
            vendorId,
            PaymobDispute("disp-100"),
            Egp(15_000),
            "fraudulent",
            "Cardholder claims unauthorized transaction",
            dueAt,
            clock);

        Assert.True(result.IsSuccess);
        Chargeback chargeback = result.Value;
        Assert.Equal(paymentIntentId, chargeback.PaymentIntentId);
        Assert.Equal(orderGroupId, chargeback.OrderGroupId);
        Assert.Equal(subOrderId, chargeback.SubOrderId);
        Assert.Equal(vendorId, chargeback.VendorId);
        Assert.Equal(Egp(15_000), chargeback.DisputedAmount);
        Assert.Equal("fraudulent", chargeback.ReasonCode);
        Assert.Equal(ChargebackStatus.Open, chargeback.Status);
        Assert.Equal(BaseUtc, chargeback.OpenedAt);
        Assert.Equal(dueAt, chargeback.EvidenceDueAt);
        Assert.Empty(chargeback.Evidences);

        ChargebackOpenedDomainEvent opened = Assert.Single(chargeback.DomainEvents.OfType<ChargebackOpenedDomainEvent>());
        Assert.Equal(chargeback.Id, opened.ChargebackId);
        Assert.Equal(subOrderId, opened.SubOrderId);
        Assert.Equal(vendorId, opened.VendorId);
        Assert.Equal(Egp(15_000), opened.DisputedAmount);
        Assert.Equal("disp-100", opened.ProviderDisputeReference.TransactionId);
    }

    [Fact]
    public void Open_WithInvalidInputs_ReturnsValidationErrors()
    {
        FakeTimeProvider clock = new(BaseUtc);
        PaymentIntentId paymentIntentId = PaymentIntentId.New(clock);

        Assert.Equal(
            DisputeErrors.InvalidSubOrderId,
            Chargeback.Open(paymentIntentId, Guid.CreateVersion7(), Guid.Empty, Guid.CreateVersion7(), PaymobDispute(), Egp(1_000), "fraud", "Reason", null, clock).Error);

        Assert.Equal(
            DisputeErrors.InvalidVendorId,
            Chargeback.Open(paymentIntentId, Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.Empty, PaymobDispute(), Egp(1_000), "fraud", "Reason", null, clock).Error);

        Assert.Equal(
            DisputeErrors.InvalidDisputedAmount,
            Chargeback.Open(paymentIntentId, Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), PaymobDispute(), Egp(0), "fraud", "Reason", null, clock).Error);

        Assert.Equal(
            DisputeErrors.ReasonRequired,
            Chargeback.Open(paymentIntentId, Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), PaymobDispute(), Egp(1_000), "fraud", "  ", null, clock).Error);

        Assert.Equal(
            DisputeErrors.InvalidEvidenceDueDate,
            Chargeback.Open(paymentIntentId, Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), PaymobDispute(), Egp(1_000), "fraud", "Reason", BaseUtc.AddMinutes(-1), clock).Error);
    }

    [Fact]
    public void SubmitEvidence_WhenOpenBeforeDeadline_TransitionsToEvidenceSubmittedAndAllowsSupplemental()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Chargeback chargeback = Chargeback.Open(
            PaymentIntentId.New(clock),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            PaymobDispute(),
            Egp(20_000),
            "product_not_received",
            "Buyer claims non-delivery",
            BaseUtc.AddDays(5),
            clock).Value;

        Guid supportUserId = Guid.CreateVersion7();
        clock.Advance(TimeSpan.FromHours(4));

        Result<Evidence> first = chargeback.SubmitEvidence(
            "delivery_proof",
            "Courier signed POD with buyer national ID",
            "https://storage.orbit.example/pod-123.pdf",
            supportUserId,
            clock);

        Assert.True(first.IsSuccess);
        Assert.Equal(ChargebackStatus.EvidenceSubmitted, chargeback.Status);
        Assert.Equal(BaseUtc.AddHours(4), chargeback.EvidenceSubmittedAt);
        Assert.Single(chargeback.Evidences);

        clock.Advance(TimeSpan.FromHours(2));
        Result<Evidence> second = chargeback.SubmitEvidence(
            "invoice",
            "VAT invoice matching shipping address",
            null,
            supportUserId,
            clock);

        Assert.True(second.IsSuccess);
        Assert.Equal(2, chargeback.Evidences.Count);
        Assert.Equal(BaseUtc.AddHours(4), chargeback.EvidenceSubmittedAt);
    }

    [Fact]
    public void SubmitEvidence_AfterDeadline_ReturnsEvidenceDeadlinePassed()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Chargeback chargeback = Chargeback.Open(
            PaymentIntentId.New(clock),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            PaymobDispute(),
            Egp(20_000),
            "product_not_received",
            "Buyer claims non-delivery",
            BaseUtc.AddDays(3),
            clock).Value;

        clock.Advance(TimeSpan.FromDays(3) + TimeSpan.FromSeconds(1));

        Result<Evidence> late = chargeback.SubmitEvidence(
            "delivery_proof",
            "Late POD",
            null,
            Guid.CreateVersion7(),
            clock);

        Assert.True(late.IsFailure);
        Assert.Equal(DisputeErrors.EvidenceDeadlinePassed, late.Error);
    }

    [Fact]
    public void AttachHoldJournalEntry_SetsOnceAndIsIdempotentForSameEntryId()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Chargeback chargeback = Chargeback.Open(
            PaymentIntentId.New(clock),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            PaymobDispute(),
            Egp(10_000),
            "fraudulent",
            "Dispute",
            null,
            clock).Value;

        JournalEntryId entryId = JournalEntryId.New(clock);
        Assert.True(chargeback.AttachHoldJournalEntry(entryId).IsSuccess);
        Assert.Equal(entryId, chargeback.HoldJournalEntryId);
        Assert.True(chargeback.AttachHoldJournalEntry(entryId).IsSuccess);

        JournalEntryId differentId = JournalEntryId.New(clock);
        Result mismatch = chargeback.AttachHoldJournalEntry(differentId);
        Assert.True(mismatch.IsFailure);
        Assert.Equal(DisputeErrors.HoldJournalEntryAlreadyAttached, mismatch.Error);
    }
}
