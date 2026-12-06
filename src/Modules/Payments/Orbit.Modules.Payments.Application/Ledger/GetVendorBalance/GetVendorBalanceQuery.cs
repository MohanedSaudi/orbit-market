using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Application.Ledger.GetVendorBalance;

internal sealed record GetVendorBalanceQuery(
    Guid VendorId,
    string CurrencyCode) : IQuery<VendorBalanceDto?>;

internal sealed class GetVendorBalanceQueryValidator : AbstractValidator<GetVendorBalanceQuery>
{
    public GetVendorBalanceQueryValidator()
    {
        RuleFor(x => x.VendorId).NotEmpty();
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
    }
}

internal sealed class GetVendorBalanceQueryHandler(
    ILedgerReadRepository ledgerReadRepository,
    TimeProvider timeProvider)
    : IQueryHandler<GetVendorBalanceQuery, VendorBalanceDto?>
{
    public async Task<Result<VendorBalanceDto?>> HandleAsync(
        GetVendorBalanceQuery request,
        CancellationToken cancellationToken)
    {
        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        VendorBalanceDto? balance = await ledgerReadRepository
            .GetVendorBalanceAsync(
                request.VendorId,
                currencyResult.Value.Code,
                timeProvider.GetUtcNow(),
                cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(balance);
    }
}
