using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Application.Ledger.PostAdTopUp;

internal sealed record PostAdTopUpCommand(
    Guid TopUpId,
    Guid StoreId,
    Guid PaymentIntentId,
    long AmountMinorUnits,
    string CurrencyCode,
    string IdempotencyKey,
    string Description) : ICommand<Guid>;

internal sealed class PostAdTopUpCommandValidator : AbstractValidator<PostAdTopUpCommand>
{
    public PostAdTopUpCommandValidator()
    {
        RuleFor(x => x.TopUpId).NotEmpty();
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.PaymentIntentId).NotEmpty();
        RuleFor(x => x.AmountMinorUnits).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(JournalEntry.MaxIdempotencyKeyLength);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(JournalEntry.MaxDescriptionLength);
    }
}

internal sealed class PostAdTopUpCommandHandler(
    IAdLedgerAccountProvider accountProvider,
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider,
    ILogger<PostAdTopUpCommandHandler> logger)
    : ICommandHandler<PostAdTopUpCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(
        PostAdTopUpCommand request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.post_ad_top_up");
        activity?.SetTag("orbit.payments.top_up_id", request.TopUpId);
        activity?.SetTag("orbit.payments.store_id", request.StoreId);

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

        Result<Money> amountResult = Money.FromMinorUnits(request.AmountMinorUnits, currencyResult.Value);
        if (amountResult.IsFailure)
        {
            return amountResult.Error;
        }

        AdLedgerAccounts accounts = await accountProvider
            .GetAdAccountsAsync(request.StoreId, currencyResult.Value, cancellationToken)
            .ConfigureAwait(false);

        Result<JournalEntry> entryResult = JournalEntry.PostAdTopUp(
            request.TopUpId,
            request.StoreId,
            request.PaymentIntentId,
            accounts.PlatformCashId,
            accounts.AdWalletLiabilityId,
            amountResult.Value,
            normalizedKey,
            request.Description,
            timeProvider);
        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        await journalEntryRepository.AddAsync(entryResult.Value, cancellationToken).ConfigureAwait(false);

        PaymentsApplicationTelemetry.AdLedgerOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "ad_top_up"),
            new KeyValuePair<string, object?>("outcome", "posted"));
        PaymentsApplicationTelemetry.AdTopUpPosted(
            logger,
            request.TopUpId,
            request.StoreId,
            request.PaymentIntentId,
            entryResult.Value.Id.Value,
            amountResult.Value.MinorUnits,
            currencyResult.Value.Code);

        return Result.Success(entryResult.Value.Id.Value);
    }
}
