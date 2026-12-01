using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Catalog.Application.Categories;

internal static partial class CategoryTelemetry
{
    public const string ActivitySourceName = "Orbit.Catalog";
    public const string MeterName = "Orbit.Catalog";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> CategoryActions =
        Meter.CreateCounter<long>(
            "orbit.catalog.categories",
            "{action}",
            "Catalog category lifecycle actions by outcome.");

    [LoggerMessage(
        EventId = 4301,
        Level = LogLevel.Information,
        Message = "Category '{CategoryId}' ('{Slug}') created by admin '{ActorUserId}'.")]
    public static partial void CategoryCreated(ILogger logger, Guid categoryId, string slug, Guid actorUserId);

    [LoggerMessage(
        EventId = 4302,
        Level = LogLevel.Information,
        Message = "Category '{CategoryId}' attribute template updated with {DefinitionCount} definitions by admin '{ActorUserId}'.")]
    public static partial void AttributeTemplateUpdated(ILogger logger, Guid categoryId, int definitionCount, Guid actorUserId);

    [LoggerMessage(
        EventId = 4303,
        Level = LogLevel.Information,
        Message = "CategoryCreated domain event processed for category '{CategoryId}' ('{Slug}').")]
    public static partial void CategoryCreatedEventHandled(ILogger logger, Guid categoryId, string slug);
}
