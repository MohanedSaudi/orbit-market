using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Reporting.FinanceTrialBalance;

internal sealed class FinanceTrialBalanceHandler(
    IPaymentsApi paymentsApi,
    TimeProvider timeProvider,
    ILogger<FinanceTrialBalanceHandler> logger)
    : IQueryHandler<FinanceTrialBalanceRequest, FinanceTrialBalanceResponse>
{
    public async Task<Result<FinanceTrialBalanceResponse>> HandleAsync(
        FinanceTrialBalanceRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.finance_trial_balance");

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        string currencyCode = currencyResult.Value.Code;
        DateTimeOffset effectiveAsOf = request.AsOfUtc.HasValue && request.AsOfUtc.Value != default
            ? request.AsOfUtc.Value.ToUniversalTime()
            : timeProvider.GetUtcNow();

        activity?.SetTag("orbit.reporting.currency", currencyCode);
        activity?.SetTag("orbit.reporting.as_of_utc", effectiveAsOf.ToString("O"));

        // Reporting never queries the payments schema directly; finance trial balance delegates to IPaymentsApi.
        TrialBalanceDto trialBalance = await paymentsApi
            .GetTrialBalanceAsync(effectiveAsOf, currencyCode, cancellationToken)
            .ConfigureAwait(false);

        bool isBalanced = trialBalance.TotalDebitsMinorUnits == trialBalance.TotalCreditsMinorUnits;
        if (!isBalanced)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Reporting.ImbalancedTrialBalance");
            ReportingTelemetry.FinanceTrialBalanceImbalanced(
                logger,
                trialBalance.CurrencyCode,
                trialBalance.AsOfUtc,
                trialBalance.TotalDebitsMinorUnits,
                trialBalance.TotalCreditsMinorUnits);

            return Error.Failure(
                "Reporting.ImbalancedTrialBalance",
                $"Trial balance for {trialBalance.CurrencyCode} is out of balance (debits={trialBalance.TotalDebitsMinorUnits}, credits={trialBalance.TotalCreditsMinorUnits}).");
        }

        FinanceTrialBalanceLine[] lines =
        [
            .. trialBalance.Lines.Select(line => new FinanceTrialBalanceLine(
                line.LedgerAccountId,
                line.AccountCode,
                line.AccountName,
                line.AccountType,
                line.TotalDebitsMinorUnits,
                line.TotalCreditsMinorUnits)),
        ];

        ReportingTelemetry.RecordQuery("finance_trial_balance", isFresh: true);
        ReportingTelemetry.FinanceTrialBalanceServed(logger, trialBalance.CurrencyCode, trialBalance.AsOfUtc, lines.Length);

        return Result.Success(new FinanceTrialBalanceResponse(
            trialBalance.AsOfUtc,
            trialBalance.CurrencyCode,
            trialBalance.TotalDebitsMinorUnits,
            trialBalance.TotalCreditsMinorUnits,
            isBalanced,
            lines));
    }
}
