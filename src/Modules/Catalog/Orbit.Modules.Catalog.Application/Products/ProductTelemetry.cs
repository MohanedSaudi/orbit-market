using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

using Orbit.Modules.Catalog.Application.Categories;

namespace Orbit.Modules.Catalog.Application.Products;

internal static partial class ProductTelemetry
{
    public static readonly Counter<long> ProductActions =
        CategoryTelemetry.Meter.CreateCounter<long>(
            "orbit.catalog.products",
            "{action}",
            "Catalog product lifecycle actions by outcome.");

    [LoggerMessage(
        EventId = 4310,
        Level = LogLevel.Information,
        Message = "Product draft '{ProductId}' created in store '{StoreId}' by user '{ActorUserId}'.")]
    public static partial void DraftCreated(ILogger logger, Guid productId, Guid storeId, Guid actorUserId);

    [LoggerMessage(
        EventId = 4311,
        Level = LogLevel.Information,
        Message = "Product '{ProductId}' in store '{StoreId}' updated by user '{ActorUserId}'.")]
    public static partial void ProductUpdated(ILogger logger, Guid productId, Guid storeId, Guid actorUserId);

    [LoggerMessage(
        EventId = 4312,
        Level = LogLevel.Information,
        Message = "Product '{ProductId}' in store '{StoreId}' submitted for moderation by user '{ActorUserId}'.")]
    public static partial void ProductSubmitted(ILogger logger, Guid productId, Guid storeId, Guid actorUserId);

    [LoggerMessage(
        EventId = 4313,
        Level = LogLevel.Information,
        Message = "Product '{ProductId}' in store '{StoreId}' approved and published by reviewer '{ReviewerUserId}'.")]
    public static partial void ProductApproved(ILogger logger, Guid productId, Guid storeId, Guid reviewerUserId);

    [LoggerMessage(
        EventId = 4314,
        Level = LogLevel.Information,
        Message = "Product '{ProductId}' in store '{StoreId}' rejected by reviewer '{ReviewerUserId}'.")]
    public static partial void ProductRejected(ILogger logger, Guid productId, Guid storeId, Guid reviewerUserId);

    [LoggerMessage(
        EventId = 4315,
        Level = LogLevel.Information,
        Message = "Product '{ProductId}' in store '{StoreId}' unpublished by user '{ActorUserId}'.")]
    public static partial void ProductUnpublished(ILogger logger, Guid productId, Guid storeId, Guid actorUserId);
}
