using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Application.Ledger.GetTrialBalance;

internal sealed record GetTrialBalanceQuery(
    DateTimeOffset AsOfUtc,
    string CurrencyCode) : IQuery<TrialBalanceDto>;

internal sealed class GetTrialBalanceQueryValidator : AbstractValidator<GetTrialBalanceQuery>
{
    public GetTrialBalanceQueryValidator()
    {
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
    }
}

internal sealed class GetTrialBalanceQueryHandler(
    ILedgerReadRepository ledgerReadRepository,
    TimeProvider timeProvider,
    ILogger<GetTrialBalanceQueryHandler> logger)
    : IQueryHandler<GetTrialBalanceQuery, TrialBalanceDto>
{
    public async Task<Result<TrialBalanceDto>> HandleAsync(
        GetTrialBalanceQuery request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.ledger.get_trial_balance");

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        DateTimeOffset effectiveAsOf = request.AsOfUtc == default
            ? timeProvider.GetUtcNow()
            : request.AsOfUtc.ToUniversalTime();

        activity?.SetTag("payments.currency", currencyResult.Value.Code);
        activity?.SetTag("payments.as_of_utc", effectiveAsOf.ToString("O"));

        TrialBalanceDto trialBalance = await ledgerReadRepository
            .GetTrialBalanceAsync(effectiveAsOf, currencyResult.Value.Code, cancellationToken)
            .ConfigureAwait(false);

        if (trialBalance.TotalDebitsMinorUnits != trialBalance.TotalCreditsMinorUnits)
        {
            activity?.SetStatus(ActivityStatusCode.Error, LedgerErrors.ImbalancedTrialBalance.Code);
            PaymentsApplicationTelemetry.TrialBalanceQueries.Add(
                1,
                new KeyValuePair<string, object?>("currency", trialBalance.CurrencyCode),
                new KeyValuePair<string, object?>("outcome", "imbalanced"));
            PaymentsApplicationTelemetry.TrialBalanceImbalanced(
                logger,
                trialBalance.CurrencyCode,
                trialBalance.AsOfUtc,
                trialBalance.TotalDebitsMinorUnits,
                trialBalance.TotalCreditsMinorUnits);

            return LedgerErrors.ImbalancedTrialBalance;
        }

        activity?.SetTag("payments.trial_balance.accounts", trialBalance.Lines.Count);
        activity?.SetTag("payments.trial_balance.total_minor_units", trialBalance.TotalDebitsMinorUnits);

        PaymentsApplicationTelemetry.TrialBalanceQueries.Add(
            1,
            new KeyValuePair<string, object?>("currency", trialBalance.CurrencyCode),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.TrialBalanceComputed(
            logger,
            trialBalance.CurrencyCode,
            trialBalance.AsOfUtc,
            trialBalance.Lines.Count,
            trialBalance.TotalDebitsMinorUnits,
            trialBalance.TotalCreditsMinorUnits);

        return Result.Success(trialBalance);
    }
}
