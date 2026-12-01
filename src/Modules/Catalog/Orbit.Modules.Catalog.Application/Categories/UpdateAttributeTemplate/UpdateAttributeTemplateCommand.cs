using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Categories.CreateCategory;

namespace Orbit.Modules.Catalog.Application.Categories.UpdateAttributeTemplate;

internal sealed record UpdateAttributeTemplateCommand(
    Guid CategoryId,
    Guid ActorUserId,
    IReadOnlyList<AttributeDefinitionInput> Definitions) : ICommand;
