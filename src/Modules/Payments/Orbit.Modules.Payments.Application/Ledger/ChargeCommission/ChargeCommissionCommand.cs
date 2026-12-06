using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Application.Ledger.ChargeCommission;

internal sealed record ChargeCommissionCommand(
    Guid SubOrderId,
    Guid VendorId,
    long CommissionMinorUnits,
    string CurrencyCode,
    string IdempotencyKey,
    string Description) : ICommand<Guid>;

internal sealed class ChargeCommissionCommandValidator : AbstractValidator<ChargeCommissionCommand>
{
    public ChargeCommissionCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.VendorId).NotEmpty();
        RuleFor(x => x.CommissionMinorUnits).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(JournalEntry.MaxIdempotencyKeyLength);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(JournalEntry.MaxDescriptionLength);
    }
}

internal sealed class ChargeCommissionCommandHandler(
    ISettlementLedgerAccountProvider accountProvider,
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider,
    ILogger<ChargeCommissionCommandHandler> logger)
    : ICommandHandler<ChargeCommissionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(
        ChargeCommissionCommand request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.charge_commission");
        activity?.SetTag("orbit.payments.sub_order_id", request.SubOrderId);
        activity?.SetTag("orbit.payments.vendor_id", request.VendorId);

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

        Result<Money> amountResult = Money.FromMinorUnits(request.CommissionMinorUnits, currencyResult.Value);
        if (amountResult.IsFailure)
        {
            return amountResult.Error;
        }

        SettlementLedgerAccounts accounts = await accountProvider
            .GetSettlementAccountsAsync(request.VendorId, currencyResult.Value, cancellationToken)
            .ConfigureAwait(false);

        Result<JournalEntry> entryResult = JournalEntry.PostCommissionCharge(
            request.SubOrderId,
            request.VendorId,
            accounts.EscrowId,
            accounts.CommissionRevenueId,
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
            new KeyValuePair<string, object?>("operation", "charge_commission"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.CommissionCharged(
            logger,
            request.SubOrderId,
            request.VendorId,
            entryResult.Value.Id.Value,
            amountResult.Value.MinorUnits,
            currencyResult.Value.Code);

        return Result.Success(entryResult.Value.Id.Value);
    }
}
