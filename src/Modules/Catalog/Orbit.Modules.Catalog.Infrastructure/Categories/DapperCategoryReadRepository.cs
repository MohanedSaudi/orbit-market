using System.Data.Common;
using System.Text.Json;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Domain.Categories;

namespace Orbit.Modules.Catalog.Infrastructure.Categories;

internal sealed class DapperCategoryReadRepository(
    IDbConnectionFactory connectionFactory) : ICategoryReadRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private const string ListAllSql = """
        SELECT id AS Id,
               name_ar AS NameAr,
               name_en AS NameEn,
               slug AS Slug,
               parent_id AS ParentId,
               is_active AS IsActive,
               attribute_template::text AS AttributeTemplateJson
        FROM "catalog".categories
        WHERE (@IncludeInactive = TRUE OR is_active = TRUE)
        ORDER BY slug ASC, id ASC;
        """;

    public async Task<IReadOnlyList<CategoryDto>> ListAllAsync(bool includeInactive, CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<CategoryRow> rows = await connection.QueryAsync<CategoryRow>(
            new CommandDefinition(
                commandText: ListAllSql,
                parameters: new { IncludeInactive = includeInactive },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(MapDto)];
    }

    internal static CategoryDto MapDto(CategoryRow row)
    {
        List<SerializedAttributeDefinition>? definitions = string.IsNullOrWhiteSpace(row.AttributeTemplateJson)
            ? null
            : JsonSerializer.Deserialize<List<SerializedAttributeDefinition>>(row.AttributeTemplateJson, SerializerOptions);

        IReadOnlyList<AttributeDefinitionDto> mappedDefinitions = definitions is null
            ? []
            : [
                .. definitions.Select(static d => new AttributeDefinitionDto(
                    d.Key,
                    new LocalizedTextDto(d.LabelAr, d.LabelEn),
                    d.DataType.ToString(),
                    d.IsRequired,
                    d.AllowedValues ?? [])),
            ];

        return new CategoryDto(
            row.Id,
            new LocalizedTextDto(row.NameAr, row.NameEn),
            row.Slug,
            row.ParentId,
            row.IsActive,
            new AttributeTemplateDto(mappedDefinitions));
    }

    internal sealed class CategoryRow
    {
        public Guid Id { get; init; }

        public string NameAr { get; init; } = string.Empty;

        public string NameEn { get; init; } = string.Empty;

        public string Slug { get; init; } = string.Empty;

        public Guid? ParentId { get; init; }

        public bool IsActive { get; init; }

        public string? AttributeTemplateJson { get; init; }
    }

    private sealed record SerializedAttributeDefinition(
        string Key,
        string LabelAr,
        string LabelEn,
        AttributeDataType DataType,
        bool IsRequired,
        List<string>? AllowedValues);
}
