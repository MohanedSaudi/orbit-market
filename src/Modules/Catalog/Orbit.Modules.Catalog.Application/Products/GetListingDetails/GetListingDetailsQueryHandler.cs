using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

namespace Orbit.Modules.Catalog.Application.Products.GetListingDetails;

internal sealed class GetListingDetailsQueryHandler(
    IListingDetailsReadRepository listingDetailsReadRepository,
    ILogger<GetListingDetailsQueryHandler> logger) : IQueryHandler<GetListingDetailsQuery, GetListingDetailsResponse>
{
    private static readonly Error ListingNotFound = Error.NotFound(
        "Catalog.Listing.NotFound",
        "Listing was not found.");

    public async Task<Result<GetListingDetailsResponse>> HandleAsync(
        GetListingDetailsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ListingReadCopyTelemetry.ActivitySource.StartActivity("catalog.get_listing_details");
        activity?.SetTag("orbit.catalog.listing_id", request.ListingId);

        ListingDetailsDto? listing = await listingDetailsReadRepository
            .GetByListingIdAsync(request.ListingId, cancellationToken)
            .ConfigureAwait(false);

        if (listing is null)
        {
            ListingReadCopyTelemetry.ListingDetailsQueries.Add(
                1,
                new KeyValuePair<string, object?>("outcome", "not_found"));
            ListingReadCopyTelemetry.ListingDetailsNotFound(logger, request.ListingId);
            return Result.Failure<GetListingDetailsResponse>(ListingNotFound);
        }

        ListingReadCopyTelemetry.ListingDetailsQueries.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "found"));
        ListingReadCopyTelemetry.ListingDetailsLoaded(
            logger,
            listing.ListingId,
            listing.Variants.Count,
            listing.InStock);

        return Result.Success(new GetListingDetailsResponse(listing));
    }
}
