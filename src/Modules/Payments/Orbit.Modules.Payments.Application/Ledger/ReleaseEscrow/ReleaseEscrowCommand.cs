using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;

internal sealed record ReleaseEscrowCommand(
    Guid SubOrderId,
    Guid VendorId,
    long ReleaseMinorUnits,
    string CurrencyCode,
    string IdempotencyKey,
    string Description) : ICommand<Guid>;

internal sealed class ReleaseEscrowCommandValidator : AbstractValidator<ReleaseEscrowCommand>
{
    public ReleaseEscrowCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.VendorId).NotEmpty();
        RuleFor(x => x.ReleaseMinorUnits).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(JournalEntry.MaxIdempotencyKeyLength);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(JournalEntry.MaxDescriptionLength);
    }
}

internal sealed class ReleaseEscrowCommandHandler(
    ISettlementLedgerAccountProvider accountProvider,
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider,
    ILogger<ReleaseEscrowCommandHandler> logger,
    IVendorPayoutHoldRepository? payoutHoldRepository = null)
    : ICommandHandler<ReleaseEscrowCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(
        ReleaseEscrowCommand request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.release_escrow");
        activity?.SetTag("orbit.payments.sub_order_id", request.SubOrderId);
        activity?.SetTag("orbit.payments.vendor_id", request.VendorId);

        if (payoutHoldRepository is not null
            && await payoutHoldRepository.IsPayoutHeldAsync(request.VendorId, cancellationToken).ConfigureAwait(false))
        {
            return PayoutErrors.VendorPayoutHeld;
        }

        string normalizedKey = request.IdempotencyKey.Trim();
        JournalEntry? existing = await journalEntryRepository
            .GetByIdempotencyKeyAsync(normalizedKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return Result.Success(existing.Id.Value);
        }

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Result<Money> amountResult = Money.FromMinorUnits(request.ReleaseMinorUnits, currencyResult.Value);
        if (amountResult.IsFailure)
        {
            return amountResult.Error;
        }

        SettlementLedgerAccounts accounts = await accountProvider
            .GetSettlementAccountsAsync(request.VendorId, currencyResult.Value, cancellationToken)
            .ConfigureAwait(false);

        Result<JournalEntry> entryResult = JournalEntry.PostEscrowRelease(
            request.SubOrderId,
            request.VendorId,
            accounts.EscrowId,
            accounts.VendorPayableId,
            amountResult.Value,
            normalizedKey,
            request.Description,
            timeProvider);
        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        await journalEntryRepository.AddAsync(entryResult.Value, cancellationToken).ConfigureAwait(false);

        PaymentsApplicationTelemetry.PaymentOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "release_escrow"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.EscrowReleased(
            logger,
            request.SubOrderId,
            request.VendorId,
            entryResult.Value.Id.Value,
            amountResult.Value.MinorUnits,
            currencyResult.Value.Code);

        return Result.Success(entryResult.Value.Id.Value);
    }
}
