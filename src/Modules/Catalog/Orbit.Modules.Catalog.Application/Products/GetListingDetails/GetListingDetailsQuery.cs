using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Products.GetListingDetails;

internal sealed record GetListingDetailsQuery(Guid ListingId)
    : IQuery<GetListingDetailsResponse>, ICacheableQuery
{
    private const string CacheKeyPrefix = "catalog:listings:details:v1:";
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(60);

    public string CacheKey => $"{CacheKeyPrefix}{ListingId:D}";

    public TimeSpan? Expiration => DefaultTtl;
}
