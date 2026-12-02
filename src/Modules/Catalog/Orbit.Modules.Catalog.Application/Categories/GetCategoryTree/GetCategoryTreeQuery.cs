using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Categories.GetCategoryTree;

internal sealed record GetCategoryTreeQuery(bool IncludeInactive = false)
    : IQuery<GetCategoryTreeResponse>, ICacheableQuery
{
    private const string ActiveCacheKey = "catalog:categories:tree:v1:active";
    private const string AllCacheKey = "catalog:categories:tree:v1:all";
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(10);

    public string CacheKey => IncludeInactive ? AllCacheKey : ActiveCacheKey;

    public TimeSpan? Expiration => DefaultTtl;
}
