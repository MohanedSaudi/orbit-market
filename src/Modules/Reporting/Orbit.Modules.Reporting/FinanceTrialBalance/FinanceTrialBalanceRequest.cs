using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reporting.FinanceTrialBalance;

internal sealed record FinanceTrialBalanceRequest(
    DateTimeOffset? AsOfUtc,
    string CurrencyCode) : IQuery<FinanceTrialBalanceResponse>;
