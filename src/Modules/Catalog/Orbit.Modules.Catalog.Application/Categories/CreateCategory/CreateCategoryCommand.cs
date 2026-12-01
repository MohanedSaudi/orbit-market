using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Categories.CreateCategory;

internal sealed record AttributeDefinitionInput(
    string Key,
    string LabelAr,
    string LabelEn,
    string DataType,
    bool IsRequired,
    IReadOnlyList<string>? AllowedValues);

internal sealed record CreateCategoryCommand(
    Guid ActorUserId,
    string NameAr,
    string NameEn,
    string Slug,
    Guid? ParentId,
    IReadOnlyList<AttributeDefinitionInput>? Attributes) : ICommand<CategoryDto>;
