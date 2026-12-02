using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Domain.Categories;

namespace Orbit.Modules.Catalog.Application.Categories.UpdateAttributeTemplate;

internal sealed class UpdateAttributeTemplateCommandHandler(
    ICategoryRepository categoryRepository,
    IListingCacheInvalidator cacheInvalidator,
    TimeProvider timeProvider,
    ILogger<UpdateAttributeTemplateCommandHandler> logger) : ICommandHandler<UpdateAttributeTemplateCommand>
{
    public async Task<Result> HandleAsync(
        UpdateAttributeTemplateCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.update_attribute_template");
        activity?.SetTag("orbit.catalog.category_id", request.CategoryId);
        activity?.SetTag("orbit.catalog.actor_user_id", request.ActorUserId);

        Category? category = await categoryRepository
            .GetByIdAsync(CategoryId.From(request.CategoryId), cancellationToken)
            .ConfigureAwait(false);
        if (category is null)
        {
            return CategoryUseCaseErrors.CategoryNotFound;
        }

        Result<AttributeTemplate> templateResult = CategoryAttributeMapper.BuildTemplate(request.Definitions);
        if (templateResult.IsFailure)
        {
            return templateResult.Error;
        }

        Result updateResult = category.UpdateAttributeTemplate(templateResult.Value, timeProvider);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await cacheInvalidator
            .InvalidateTagsAsync([ListingCacheTags.CategoryTree], cancellationToken)
            .ConfigureAwait(false);

        CategoryTelemetry.CategoryActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "update_attribute_template"),
            new KeyValuePair<string, object?>("outcome", "updated"));
        CategoryTelemetry.AttributeTemplateUpdated(
            logger,
            category.Id.Value,
            templateResult.Value.Definitions.Count,
            request.ActorUserId);

        return Result.Success();
    }
}
