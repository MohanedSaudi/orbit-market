using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.StoreCopies.GetStoreSummary;

internal sealed class GetStoreSummaryQueryHandler(
    IStoreSummaryReadRepository storeSummaryReadRepository) : IQueryHandler<GetStoreSummaryQuery, GetStoreSummaryResponse>
{
    public async Task<Result<GetStoreSummaryResponse>> HandleAsync(
        GetStoreSummaryQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        StoreSummaryDto? summary = await storeSummaryReadRepository
            .GetByIdAsync(request.StoreId, cancellationToken)
            .ConfigureAwait(false);

        return summary is null
            ? Result.Failure<GetStoreSummaryResponse>(StoreSummaryUseCaseErrors.StoreNotFound)
            : Result.Success(new GetStoreSummaryResponse(summary));
    }
}
