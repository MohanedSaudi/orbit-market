using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Categories.CreateCategory;

internal sealed class CreateCategoryCommandHandler(
    ICategoryRepository categoryRepository,
    TimeProvider timeProvider,
    ILogger<CreateCategoryCommandHandler> logger) : ICommandHandler<CreateCategoryCommand, CategoryDto>
{
    public async Task<Result<CategoryDto>> HandleAsync(
        CreateCategoryCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.create_category");
        activity?.SetTag("orbit.catalog.slug", request.Slug);
        activity?.SetTag("orbit.catalog.actor_user_id", request.ActorUserId);

        CategoryId? parentId = null;
        if (request.ParentId.HasValue)
        {
            parentId = CategoryId.From(request.ParentId.Value);
            Category? parent = await categoryRepository
                .GetByIdAsync(parentId, cancellationToken)
                .ConfigureAwait(false);
            if (parent is null)
            {
                return CategoryUseCaseErrors.ParentCategoryNotFound;
            }
        }

        Result<LocalizedText> nameResult = LocalizedText.Create(request.NameAr, request.NameEn);
        if (nameResult.IsFailure)
        {
            return Result.Failure<CategoryDto>(nameResult.Error);
        }

        Result<AttributeTemplate> templateResult = CategoryAttributeMapper.BuildTemplate(request.Attributes);
        if (templateResult.IsFailure)
        {
            return Result.Failure<CategoryDto>(templateResult.Error);
        }

        Result<Category> categoryResult = Category.Create(
            nameResult.Value,
            request.Slug,
            parentId,
            templateResult.Value,
            timeProvider);
        if (categoryResult.IsFailure)
        {
            return Result.Failure<CategoryDto>(categoryResult.Error);
        }

        Category category = categoryResult.Value;
        bool slugExists = await categoryRepository
            .SlugExistsAsync(category.Slug, excludingId: null, cancellationToken)
            .ConfigureAwait(false);
        if (slugExists)
        {
            return CategoryUseCaseErrors.SlugAlreadyExists;
        }

        await categoryRepository.AddAsync(category, cancellationToken).ConfigureAwait(false);

        CategoryTelemetry.CategoryActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "create"),
            new KeyValuePair<string, object?>("outcome", "created"));
        CategoryTelemetry.CategoryCreated(logger, category.Id.Value, category.Slug, request.ActorUserId);

        return Result.Success(CategoryAttributeMapper.ToDto(category));
    }
}
