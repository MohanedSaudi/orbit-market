using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Reconciliation;

namespace Orbit.Modules.Payments.Application.Reconciliation.GetReconciliationReport;

internal sealed record GetReconciliationReportQuery(
    DateOnly ReportDate,
    string CurrencyCode = "EGP",
    string? ProviderName = null) : IQuery<ReconciliationRunDto>;

internal sealed class GetReconciliationReportQueryValidator : AbstractValidator<GetReconciliationReportQuery>
{
    public GetReconciliationReportQueryValidator()
    {
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
    }
}

internal sealed class GetReconciliationReportQueryHandler(
    IReconciliationReadRepository readRepository,
    IProviderSettlementReportClient providerReportClient)
    : IQueryHandler<GetReconciliationReportQuery, ReconciliationRunDto>
{
    public async Task<Result<ReconciliationRunDto>> HandleAsync(
        GetReconciliationReportQuery request,
        CancellationToken cancellationToken)
    {
        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        string providerName = string.IsNullOrWhiteSpace(request.ProviderName)
            ? providerReportClient.ProviderName.Trim().ToLowerInvariant()
            : request.ProviderName.Trim().ToLowerInvariant();

        ReconciliationRunDto? report = await readRepository
            .GetByDateAsync(request.ReportDate, providerName, currencyResult.Value.Code, cancellationToken)
            .ConfigureAwait(false);

        return report is null
            ? ReconciliationErrors.ReportNotFound
            : Result.Success(report);
    }
}
