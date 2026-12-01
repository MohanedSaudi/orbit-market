using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Categories;

internal sealed record AttributeTemplate
{
    public static readonly AttributeTemplate Empty = new([]);

    private AttributeTemplate()
    {
        Definitions = [];
    }

    internal AttributeTemplate(IReadOnlyList<AttributeDefinition> definitions)
    {
        Definitions = definitions;
    }

    public IReadOnlyList<AttributeDefinition> Definitions { get; private set; }

    public static Result<AttributeTemplate> Create(IEnumerable<AttributeDefinition>? definitions)
    {
        if (definitions is null)
        {
            return Result.Success(Empty);
        }

        List<AttributeDefinition> list = [];
        HashSet<string> seenKeys = new(StringComparer.OrdinalIgnoreCase);

        foreach (AttributeDefinition definition in definitions)
        {
            ArgumentNullException.ThrowIfNull(definition);
            if (!seenKeys.Add(definition.Key))
            {
                return CategoryErrors.DuplicateAttributeKey(definition.Key);
            }

            list.Add(definition);
        }

        return list.Count == 0
            ? Result.Success(Empty)
            : Result.Success(new AttributeTemplate(list.AsReadOnly()));
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> CollectViolations(
        IReadOnlyDictionary<string, string>? attributes)
    {
        Dictionary<string, IReadOnlyList<string>> violations = new(StringComparer.Ordinal);
        if (Definitions.Count == 0)
        {
            return violations;
        }

        Dictionary<string, string>? lookup = attributes is null
            ? null
            : new Dictionary<string, string>(attributes, StringComparer.OrdinalIgnoreCase);

        foreach (AttributeDefinition definition in Definitions)
        {
            string? value = null;
            lookup?.TryGetValue(definition.Key, out value);

            string? error = definition.ValidateValue(value);
            if (error is not null)
            {
                violations[$"attributes.{definition.Key}"] = [error];
            }
        }

        return violations;
    }

    public Result ValidateAttributes(IReadOnlyDictionary<string, string>? attributes)
    {
        IReadOnlyDictionary<string, IReadOnlyList<string>> violations = CollectViolations(attributes);
        return violations.Count == 0
            ? Result.Success()
            : CategoryErrors.InvalidAttributes(violations);
    }

    public bool Equals(AttributeTemplate? other)
    {
        if (other is null)
        {
            return false;
        }

        return ReferenceEquals(this, other) || Definitions.SequenceEqual(other.Definitions);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        foreach (AttributeDefinition definition in Definitions)
        {
            hash.Add(definition);
        }

        return hash.ToHashCode();
    }
}
