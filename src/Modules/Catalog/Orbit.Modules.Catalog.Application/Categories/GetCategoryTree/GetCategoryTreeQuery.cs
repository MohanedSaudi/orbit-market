using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Categories.GetCategoryTree;

internal sealed record GetCategoryTreeQuery(bool IncludeInactive = false) : IQuery<GetCategoryTreeResponse>;
