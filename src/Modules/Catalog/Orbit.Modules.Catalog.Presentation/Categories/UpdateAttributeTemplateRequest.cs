namespace Orbit.Modules.Catalog.Presentation.Categories;

internal sealed record UpdateAttributeTemplateRequest(
    IReadOnlyList<AttributeDefinitionRequest> Definitions);
