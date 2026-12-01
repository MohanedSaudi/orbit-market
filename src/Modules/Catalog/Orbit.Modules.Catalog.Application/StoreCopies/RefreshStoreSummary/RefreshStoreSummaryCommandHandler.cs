using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Domain.StoreCopies;

namespace Orbit.Modules.Catalog.Application.StoreCopies.RefreshStoreSummary;

internal sealed class RefreshStoreSummaryCommandHandler(
    IStoreSummaryRepository storeSummaryRepository,
    TimeProvider timeProvider,
    ILogger<RefreshStoreSummaryCommandHandler> logger) : ICommandHandler<RefreshStoreSummaryCommand, StoreSummaryDto>
{
    public async Task<Result<StoreSummaryDto>> HandleAsync(
        RefreshStoreSummaryCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.refresh_store_summary");
        activity?.SetTag("orbit.catalog.store_id", request.StoreId);
        activity?.SetTag("orbit.catalog.aggregate_version", request.SourceAggregateVersion);

        StoreSummaryId storeSummaryId = StoreSummaryId.From(request.StoreId);
        StoreSummary? existing = await storeSummaryRepository
            .GetByIdAsync(storeSummaryId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            Result<StoreSummary> created = StoreSummary.Create(
                storeSummaryId,
                request.Name,
                request.NameAr,
                request.IsActive,
                request.SourceAggregateVersion,
                timeProvider);

            if (created.IsFailure)
            {
                return Result.Failure<StoreSummaryDto>(created.Error);
            }

            await storeSummaryRepository.AddAsync(created.Value, cancellationToken).ConfigureAwait(false);
            StoreSummaryTelemetry.StoreSummaryUpdates.Add(1, new KeyValuePair<string, object?>("outcome", "created"));
            StoreSummaryTelemetry.StoreSummaryRefreshed(logger, request.StoreId, created.Value.IsActive, created.Value.SourceAggregateVersion);
            return Result.Success(ToDto(created.Value));
        }

        if (request.SourceAggregateVersion > 0 && request.SourceAggregateVersion < existing.SourceAggregateVersion)
        {
            StoreSummaryTelemetry.StoreSummaryUpdates.Add(1, new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            return Result.Success(ToDto(existing));
        }

        Result refreshResult = existing.Refresh(
            request.Name,
            request.NameAr,
            request.IsActive,
            request.SourceAggregateVersion,
            timeProvider);
        if (refreshResult.IsFailure)
        {
            return Result.Failure<StoreSummaryDto>(refreshResult.Error);
        }

        StoreSummaryTelemetry.StoreSummaryUpdates.Add(1, new KeyValuePair<string, object?>("outcome", "updated"));
        StoreSummaryTelemetry.StoreSummaryRefreshed(logger, request.StoreId, existing.IsActive, existing.SourceAggregateVersion);
        return Result.Success(ToDto(existing));
    }

    private static StoreSummaryDto ToDto(StoreSummary summary) =>
        new(
            summary.Id.Value,
            summary.Name,
            summary.NameAr,
            summary.IsActive,
            summary.RefreshedAt);
}
