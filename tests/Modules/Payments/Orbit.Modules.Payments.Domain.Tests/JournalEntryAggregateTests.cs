using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Ledger.Events;

namespace Orbit.Modules.Payments.Domain.Tests;

public sealed class JournalEntryAggregateTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static Money Egp(long piastres) => Money.FromMinorUnits(piastres, Currency.Egp).Value;

    [Fact]
    public void Post_WithBalancedMultiLineEntry_SucceedsAndRaisesDomainEvent()
    {
        FakeTimeProvider clock = new(BaseUtc);
        LedgerAccountId escrowId = LedgerAccountId.New(clock);
        LedgerAccountId vendorPayableId = LedgerAccountId.New(clock);
        LedgerAccountId commissionRevenueId = LedgerAccountId.New(clock);

        Result<JournalEntry> result = JournalEntry.Post(
            referenceType: "EscrowRelease",
            referenceId: "suborder-001",
            idempotencyKey: "escrow-release:suborder-001",
            description: "Release escrow and charge 10% commission",
            lines:
            [
                JournalLineInput.Debit(escrowId, Egp(10_000), "Release buyer escrow"),
                JournalLineInput.Credit(vendorPayableId, Egp(9_000), "Credit vendor payable"),
                JournalLineInput.Credit(commissionRevenueId, Egp(1_000), "Charge platform commission"),
            ],
            timeProvider: clock);

        Assert.True(result.IsSuccess);
        JournalEntry entry = result.Value;
        Assert.Equal(Currency.Egp, entry.Currency);
        Assert.Equal(Egp(10_000), entry.TotalDebits);
        Assert.Equal(Egp(10_000), entry.TotalCredits);
        Assert.Equal(3, entry.Lines.Count);
        Assert.Null(entry.ReversedEntryId);
        Assert.Equal(BaseUtc, entry.PostedAt);

        JournalEntryPostedDomainEvent ev = Assert.Single(entry.DomainEvents.OfType<JournalEntryPostedDomainEvent>());
        Assert.Equal(entry.Id, ev.JournalEntryId);
        Assert.Equal(Egp(10_000), ev.TotalAmount);
    }

    [Fact]
    public void Post_WithUnbalancedDebitsAndCredits_ReturnsUnbalancedEntryError()
    {
        FakeTimeProvider clock = new(BaseUtc);
        LedgerAccountId cashId = LedgerAccountId.New(clock);
        LedgerAccountId escrowId = LedgerAccountId.New(clock);

        Result<JournalEntry> result = JournalEntry.Post(
            referenceType: "PaymentCapture",
            referenceId: "pi-001",
            idempotencyKey: "capture:pi-001",
            description: "Unbalanced entry",
            lines:
            [
                JournalLineInput.Debit(cashId, Egp(10_000)),
                JournalLineInput.Credit(escrowId, Egp(9_999)),
            ],
            timeProvider: clock);

        Assert.True(result.IsFailure);
        Assert.Equal(LedgerErrors.UnbalancedEntry, result.Error);
    }

    [Fact]
    public void Post_WithFewerThanTwoLines_ReturnsInsufficientLines()
    {
        FakeTimeProvider clock = new(BaseUtc);
        LedgerAccountId cashId = LedgerAccountId.New(clock);

        Result<JournalEntry> singleLine = JournalEntry.Post(
            "PaymentCapture",
            "pi-002",
            "capture:pi-002",
            "Single line",
            [JournalLineInput.Debit(cashId, Egp(1_000))],
            clock);

        Assert.True(singleLine.IsFailure);
        Assert.Equal(LedgerErrors.InsufficientLines, singleLine.Error);

        Result<JournalEntry> empty = JournalEntry.Post(
            "PaymentCapture",
            "pi-003",
            "capture:pi-003",
            "Empty lines",
            [],
            clock);

        Assert.True(empty.IsFailure);
        Assert.Equal(LedgerErrors.InsufficientLines, empty.Error);
    }

    [Fact]
    public void Post_WithZeroAmountLine_ReturnsInvalidLineAmount()
    {
        FakeTimeProvider clock = new(BaseUtc);
        LedgerAccountId a1 = LedgerAccountId.New(clock);
        LedgerAccountId a2 = LedgerAccountId.New(clock);

        Result<JournalEntry> result = JournalEntry.Post(
            "PaymentCapture",
            "pi-004",
            "capture:pi-004",
            "Zero line",
            [
                JournalLineInput.Debit(a1, Money.Zero(Currency.Egp)),
                JournalLineInput.Credit(a2, Money.Zero(Currency.Egp)),
            ],
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(LedgerErrors.InvalidLineAmount, result.Error);
    }

    [Fact]
    public void Post_WithMixedCurrencies_ReturnsCurrencyMismatch()
    {
        FakeTimeProvider clock = new(BaseUtc);
        LedgerAccountId a1 = LedgerAccountId.New(clock);
        LedgerAccountId a2 = LedgerAccountId.New(clock);

        Result<JournalEntry> result = JournalEntry.Post(
            "PaymentCapture",
            "pi-005",
            "capture:pi-005",
            "Cross-currency entry",
            [
                JournalLineInput.Debit(a1, Egp(1_000)),
                JournalLineInput.Credit(a2, Money.FromMinorUnits(1_000, Currency.Sar).Value),
            ],
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(LedgerErrors.CurrencyMismatch, result.Error);
    }

    [Fact]
    public void Post_WithMissingMetadata_ReturnsValidationErrors()
    {
        FakeTimeProvider clock = new(BaseUtc);
        LedgerAccountId a1 = LedgerAccountId.New(clock);
        LedgerAccountId a2 = LedgerAccountId.New(clock);
        JournalLineInput[] lines = [JournalLineInput.Debit(a1, Egp(500)), JournalLineInput.Credit(a2, Egp(500))];

        Assert.Equal(LedgerErrors.InvalidReference, JournalEntry.Post(" ", "ref-1", "k1", "desc", lines, clock).Error);
        Assert.Equal(LedgerErrors.InvalidReference, JournalEntry.Post("Capture", " ", "k1", "desc", lines, clock).Error);
        Assert.Equal(LedgerErrors.InvalidIdempotencyKey, JournalEntry.Post("Capture", "ref-1", " ", "desc", lines, clock).Error);
        Assert.Equal(LedgerErrors.InvalidDescription, JournalEntry.Post("Capture", "ref-1", "k1", " ", lines, clock).Error);
    }

    [Fact]
    public void CreateReversal_CreatesBalancedMirrorEntryWithoutMutatingOriginal()
    {
        FakeTimeProvider clock = new(BaseUtc);
        LedgerAccountId cashId = LedgerAccountId.New(clock);
        LedgerAccountId escrowId = LedgerAccountId.New(clock);

        JournalEntry original = JournalEntry.Post(
            "PaymentCapture",
            "pi-rev-1",
            "capture:pi-rev-1",
            "Initial capture",
            [
                JournalLineInput.Debit(cashId, Egp(7_500), "Cash in"),
                JournalLineInput.Credit(escrowId, Egp(7_500), "Hold in escrow"),
            ],
            clock).Value;
        original.ClearDomainEvents();

        clock.Advance(TimeSpan.FromMinutes(10));
        Result<JournalEntry> reversalResult = original.CreateReversal("reverse:pi-rev-1", "Full refund issued", clock);

        Assert.True(reversalResult.IsSuccess);
        JournalEntry reversal = reversalResult.Value;

        Assert.Equal(original.Id, reversal.ReversedEntryId);
        Assert.Equal(original.TotalDebits, reversal.TotalDebits);
        Assert.Equal(original.TotalCredits, reversal.TotalCredits);
        Assert.Equal(original.Lines.Count, reversal.Lines.Count);

        // Original lines are untouched; reversal lines swap debit and credit.
        Assert.Equal(Egp(7_500), original.Lines[0].Debit);
        Assert.Equal(Money.Zero(Currency.Egp), original.Lines[0].Credit);
        Assert.Equal(Money.Zero(Currency.Egp), reversal.Lines[0].Debit);
        Assert.Equal(Egp(7_500), reversal.Lines[0].Credit);
        Assert.Equal(cashId, reversal.Lines[0].LedgerAccountId);

        Assert.Equal(Egp(7_500), reversal.Lines[1].Debit);
        Assert.Equal(Money.Zero(Currency.Egp), reversal.Lines[1].Credit);
        Assert.Equal(escrowId, reversal.Lines[1].LedgerAccountId);

        LedgerReversalPostedDomainEvent ev = Assert.Single(reversal.DomainEvents.OfType<LedgerReversalPostedDomainEvent>());
        Assert.Equal(reversal.Id, ev.ReversalEntryId);
        Assert.Equal(original.Id, ev.ReversedEntryId);
        Assert.Empty(original.DomainEvents);

        // Reversing a reversal is forbidden.
        Result<JournalEntry> doubleReversal = reversal.CreateReversal("reverse:again", "Invalid", clock);
        Assert.True(doubleReversal.IsFailure);
        Assert.Equal(LedgerErrors.CannotReverseReversal, doubleReversal.Error);
    }

    [Fact]
    public void PostCommissionCharge_CreatesBalancedEntryAndRaisesCommissionChargedEvent()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid subOrderId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        LedgerAccountId escrowId = LedgerAccountId.New(clock);
        LedgerAccountId commissionRevenueId = LedgerAccountId.New(clock);

        Result<JournalEntry> result = JournalEntry.PostCommissionCharge(
            subOrderId,
            vendorId,
            escrowId,
            commissionRevenueId,
            Egp(1_250),
            $"commission:{subOrderId:N}",
            "R1 commission charge",
            clock);

        Assert.True(result.IsSuccess);
        JournalEntry entry = result.Value;
        Assert.Equal("CommissionCharge", entry.ReferenceType);
        Assert.Equal(subOrderId.ToString("D"), entry.ReferenceId);
        Assert.Equal(Egp(1_250), entry.TotalDebits);
        Assert.Equal(Egp(1_250), entry.TotalCredits);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == escrowId && l.Debit.MinorUnits == 1_250);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == commissionRevenueId && l.Credit.MinorUnits == 1_250);

        CommissionChargedDomainEvent ev = Assert.Single(entry.DomainEvents.OfType<CommissionChargedDomainEvent>());
        Assert.Equal(entry.Id, ev.JournalEntryId);
        Assert.Equal(subOrderId, ev.SubOrderId);
        Assert.Equal(vendorId, ev.VendorId);
        Assert.Equal(Egp(1_250), ev.CommissionAmount);
    }

    [Fact]
    public void PostEscrowRelease_CreatesBalancedEntryAndRaisesEscrowReleasedAndVendorBalanceCreditedEvents()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid subOrderId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        LedgerAccountId escrowId = LedgerAccountId.New(clock);
        LedgerAccountId vendorPayableId = LedgerAccountId.New(clock);

        Result<JournalEntry> result = JournalEntry.PostEscrowRelease(
            subOrderId,
            vendorId,
            escrowId,
            vendorPayableId,
            Egp(13_750),
            $"escrow-release:{subOrderId:N}",
            "Release escrow to vendor payable",
            clock);

        Assert.True(result.IsSuccess);
        JournalEntry entry = result.Value;
        Assert.Equal("EscrowRelease", entry.ReferenceType);
        Assert.Equal(subOrderId.ToString("D"), entry.ReferenceId);
        Assert.Equal(Egp(13_750), entry.TotalDebits);
        Assert.Equal(Egp(13_750), entry.TotalCredits);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == escrowId && l.Debit.MinorUnits == 13_750);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == vendorPayableId && l.Credit.MinorUnits == 13_750);

        EscrowReleasedDomainEvent released = Assert.Single(entry.DomainEvents.OfType<EscrowReleasedDomainEvent>());
        Assert.Equal(entry.Id, released.JournalEntryId);
        Assert.Equal(subOrderId, released.SubOrderId);
        Assert.Equal(vendorId, released.VendorId);
        Assert.Equal(Egp(13_750), released.Amount);

        VendorBalanceCreditedDomainEvent credited = Assert.Single(entry.DomainEvents.OfType<VendorBalanceCreditedDomainEvent>());
        Assert.Equal(entry.Id, credited.JournalEntryId);
        Assert.Equal(vendorId, credited.VendorId);
        Assert.Equal(Egp(13_750), credited.Amount);
    }

    [Fact]
    public void PostCommissionChargeAndEscrowRelease_RejectEmptyIdentifiersAndZeroAmounts()
    {
        FakeTimeProvider clock = new(BaseUtc);
        LedgerAccountId a1 = LedgerAccountId.New(clock);
        LedgerAccountId a2 = LedgerAccountId.New(clock);
        Guid validId = Guid.CreateVersion7();

        Assert.Equal(
            LedgerErrors.InvalidReference,
            JournalEntry.PostCommissionCharge(Guid.Empty, validId, a1, a2, Egp(100), "k1", "desc", clock).Error);
        Assert.Equal(
            LedgerErrors.InvalidOwnerId,
            JournalEntry.PostCommissionCharge(validId, Guid.Empty, a1, a2, Egp(100), "k2", "desc", clock).Error);
        Assert.Equal(
            LedgerErrors.InvalidLineAmount,
            JournalEntry.PostCommissionCharge(validId, validId, a1, a2, Money.Zero(Currency.Egp), "k3", "desc", clock).Error);

        Assert.Equal(
            LedgerErrors.InvalidReference,
            JournalEntry.PostEscrowRelease(Guid.Empty, validId, a1, a2, Egp(100), "k4", "desc", clock).Error);
        Assert.Equal(
            LedgerErrors.InvalidOwnerId,
            JournalEntry.PostEscrowRelease(validId, Guid.Empty, a1, a2, Egp(100), "k5", "desc", clock).Error);
        Assert.Equal(
            LedgerErrors.InvalidLineAmount,
            JournalEntry.PostEscrowRelease(validId, validId, a1, a2, Money.Zero(Currency.Egp), "k6", "desc", clock).Error);
    }
}
