using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories.GetCategoryTree;
using Orbit.Modules.Catalog.Application.Products.GetListingDetails;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Contracts.Dtos;

using StackExchange.Redis;

namespace Orbit.Modules.Catalog.Infrastructure.Caching;

internal sealed class ListingCache(
    IConnectionMultiplexer redis,
    ILogger<ListingCache> logger) : IQueryCache
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TagTtlBuffer = TimeSpan.FromMinutes(5);
    private static readonly MethodInfo GenericSuccessMethod = typeof(Result)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(static m => m.Name == nameof(Result.Success) && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);

    public async Task<TResponse?> GetAsync<TResponse>(string key, CancellationToken cancellationToken)
        where TResponse : Result
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            IDatabase db = redis.GetDatabase();
            RedisValue raw = await db.StringGetAsync(key).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (!raw.HasValue)
            {
                RecordEvent("miss");
                return null;
            }

            TResponse? parsed = DeserializeResult<TResponse>(raw.ToString());
            RecordEvent(parsed is null ? "miss" : "hit");
            return parsed;
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            RecordEvent("error");
            SearchListingsTelemetry.CacheOperationFailed(logger, "get", key, ex);
            return null;
        }
    }

    public async Task SetAsync<TResponse>(
        string key,
        TResponse response,
        TimeSpan? expiration,
        CancellationToken cancellationToken)
        where TResponse : Result
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(response);
        cancellationToken.ThrowIfCancellationRequested();

        if (!response.IsSuccess)
        {
            return;
        }

        if (!TryExtractValue(response, out object? value) || value is null)
        {
            return;
        }

        TimeSpan ttl = expiration is { TotalSeconds: > 0 } ? expiration.Value : DefaultTtl;
        string json = JsonSerializer.Serialize(value, value.GetType(), SerializerOptions);
        HashSet<string> tags = ExtractTags(key, value);

        try
        {
            IDatabase db = redis.GetDatabase();
            IBatch batch = db.CreateBatch();
            List<Task> tasks = [batch.StringSetAsync(key, json, ttl)];

            TimeSpan tagTtl = ttl + TagTtlBuffer;
            foreach (string tag in tags)
            {
                tasks.Add(batch.SetAddAsync(tag, key));
                tasks.Add(batch.KeyExpireAsync(tag, tagTtl));
            }

            batch.Execute();
            await Task.WhenAll(tasks).WaitAsync(cancellationToken).ConfigureAwait(false);
            RecordEvent("set");
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            RecordEvent("error");
            SearchListingsTelemetry.CacheOperationFailed(logger, "set", key, ex);
        }
    }

    private static TResponse? DeserializeResult<TResponse>(string json)
        where TResponse : Result
    {
        if (typeof(TResponse) == typeof(Result<SearchListingsResponse>))
        {
            SearchListingsResponse? searchValue = JsonSerializer.Deserialize<SearchListingsResponse>(json, SerializerOptions);
            return searchValue is null ? null : (TResponse)(object)Result.Success(searchValue);
        }

        if (typeof(TResponse) == typeof(Result<GetListingDetailsResponse>))
        {
            GetListingDetailsResponse? detailsValue = JsonSerializer.Deserialize<GetListingDetailsResponse>(json, SerializerOptions);
            return detailsValue is null ? null : (TResponse)(object)Result.Success(detailsValue);
        }

        if (typeof(TResponse) == typeof(Result<GetCategoryTreeResponse>))
        {
            GetCategoryTreeResponse? treeValue = JsonSerializer.Deserialize<GetCategoryTreeResponse>(json, SerializerOptions);
            return treeValue is null ? null : (TResponse)(object)Result.Success(treeValue);
        }

        Type responseType = typeof(TResponse);
        if (!responseType.IsGenericType || responseType.GetGenericTypeDefinition() != typeof(Result<>))
        {
            return null;
        }

        Type valueType = responseType.GetGenericArguments()[0];
        object? value = JsonSerializer.Deserialize(json, valueType, SerializerOptions);
        if (value is null)
        {
            return null;
        }

        MethodInfo closedSuccess = GenericSuccessMethod.MakeGenericMethod(valueType);
        return (TResponse?)closedSuccess.Invoke(null, [value]);
    }

    private static bool TryExtractValue<TResponse>(TResponse response, out object? value)
        where TResponse : Result
    {
        if (response is Result<SearchListingsResponse> searchResult)
        {
            value = searchResult.Value;
            return true;
        }

        if (response is Result<GetListingDetailsResponse> detailsResult)
        {
            value = detailsResult.Value;
            return true;
        }

        if (response is Result<GetCategoryTreeResponse> treeResult)
        {
            value = treeResult.Value;
            return true;
        }

        Type responseType = typeof(TResponse);
        if (responseType.IsGenericType && responseType.GetGenericTypeDefinition() == typeof(Result<>))
        {
            PropertyInfo? valueProperty = responseType.GetProperty("Value");
            if (valueProperty is not null)
            {
                value = valueProperty.GetValue(response);
                return true;
            }
        }

        value = null;
        return false;
    }

    private static HashSet<string> ExtractTags(string key, object value)
    {
        if (value is GetCategoryTreeResponse)
        {
            return new HashSet<string>(StringComparer.Ordinal) { ListingCacheTags.CategoryTree };
        }

        HashSet<string> tags = new(StringComparer.Ordinal) { ListingCacheTags.AllListings };

        const string categoryMarker = ":c:";
        int markerIdx = key.IndexOf(categoryMarker, StringComparison.Ordinal);
        if (markerIdx >= 0)
        {
            int idStart = markerIdx + categoryMarker.Length;
            int idEnd = key.IndexOf(':', idStart);
            if (idEnd > idStart && Guid.TryParse(key.AsSpan(idStart, idEnd - idStart), out Guid queriedCategoryId))
            {
                tags.Add(ListingCacheTags.ForCategory(queriedCategoryId));
            }
        }

        if (value is SearchListingsResponse searchResponse)
        {
            foreach (ListingSummaryDto item in searchResponse.Items)
            {
                tags.Add(ListingCacheTags.ForCategory(item.CategoryId));
                tags.Add(ListingCacheTags.ForStore(item.StoreId));
                tags.Add(ListingCacheTags.ForProduct(item.ProductId));
            }
        }
        else if (value is GetListingDetailsResponse detailsResponse)
        {
            ListingDetailsDto listing = detailsResponse.Listing;
            tags.Add(ListingCacheTags.ForCategory(listing.CategoryId));
            tags.Add(ListingCacheTags.ForStore(listing.StoreId));
            tags.Add(ListingCacheTags.ForProduct(listing.ListingId));
        }

        return tags;
    }

    private static void RecordEvent(string outcome) =>
        SearchListingsTelemetry.CacheEvents.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
}

internal sealed class NoOpQueryCache : IQueryCache
{
    public Task<TResponse?> GetAsync<TResponse>(string key, CancellationToken cancellationToken)
        where TResponse : Result
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<TResponse?>(null);
    }

    public Task SetAsync<TResponse>(
        string key,
        TResponse response,
        TimeSpan? expiration,
        CancellationToken cancellationToken)
        where TResponse : Result
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
