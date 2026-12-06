using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;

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
    TimeProvider timeProvider)
    : IQueryHandler<GetTrialBalanceQuery, TrialBalanceDto>
{
    public async Task<Result<TrialBalanceDto>> HandleAsync(
        GetTrialBalanceQuery request,
        CancellationToken cancellationToken)
    {
        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        DateTimeOffset effectiveAsOf = request.AsOfUtc == default
            ? timeProvider.GetUtcNow()
            : request.AsOfUtc.ToUniversalTime();

        TrialBalanceDto trialBalance = await ledgerReadRepository
            .GetTrialBalanceAsync(effectiveAsOf, currencyResult.Value.Code, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(trialBalance);
    }
}
