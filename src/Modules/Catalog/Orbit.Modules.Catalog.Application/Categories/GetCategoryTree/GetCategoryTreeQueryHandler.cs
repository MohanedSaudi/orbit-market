using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Categories.GetCategoryTree;

internal sealed class GetCategoryTreeQueryHandler(
    ICategoryReadRepository categoryReadRepository) : IQueryHandler<GetCategoryTreeQuery, GetCategoryTreeResponse>
{
    public async Task<Result<GetCategoryTreeResponse>> HandleAsync(
        GetCategoryTreeQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<CategoryDto> allCategories = await categoryReadRepository
            .ListAllAsync(request.IncludeInactive, cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, List<CategoryDto>> childrenByParent = [];
        HashSet<Guid> presentIds = [.. allCategories.Select(static c => c.Id)];
        List<CategoryDto> roots = [];

        foreach (CategoryDto category in allCategories.OrderBy(static c => c.Slug, StringComparer.Ordinal))
        {
            if (category.ParentId is { } parentId && presentIds.Contains(parentId))
            {
                if (!childrenByParent.TryGetValue(parentId, out List<CategoryDto>? siblings))
                {
                    siblings = [];
                    childrenByParent[parentId] = siblings;
                }

                siblings.Add(category);
            }
            else
            {
                roots.Add(category);
            }
        }

        IReadOnlyList<CategoryTreeNodeDto> tree = [.. roots.Select(root => BuildNode(root, childrenByParent))];
        return Result.Success(new GetCategoryTreeResponse(tree));
    }

    private static CategoryTreeNodeDto BuildNode(
        CategoryDto current,
        Dictionary<Guid, List<CategoryDto>> childrenByParent)
    {
        IReadOnlyList<CategoryTreeNodeDto> children = childrenByParent.TryGetValue(current.Id, out List<CategoryDto>? directChildren)
            ? [.. directChildren.Select(child => BuildNode(child, childrenByParent))]
            : [];

        return new CategoryTreeNodeDto(
            current.Id,
            current.Name,
            current.Slug,
            current.ParentId,
            current.IsActive,
            current.AttributeTemplate,
            children);
    }
}
