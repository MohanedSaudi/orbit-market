using System.Globalization;
using System.Text.RegularExpressions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Domain.Categories;

internal sealed partial record AttributeDefinition
{
    public const int MaxKeyLength = 64;
    public const int MaxAllowedValueLength = 120;

    private AttributeDefinition()
    {
        Key = string.Empty;
        Label = LocalizedText.Empty;
        AllowedValues = [];
    }

    internal AttributeDefinition(
        string key,
        LocalizedText label,
        AttributeDataType dataType,
        bool isRequired,
        IReadOnlyList<string> allowedValues)
    {
        Key = key;
        Label = label;
        DataType = dataType;
        IsRequired = isRequired;
        AllowedValues = allowedValues;
    }

    public string Key { get; private set; }

    public LocalizedText Label { get; private set; }

    public AttributeDataType DataType { get; private set; }

    public bool IsRequired { get; private set; }

    public IReadOnlyList<string> AllowedValues { get; private set; }

    public static Result<AttributeDefinition> Create(
        string? key,
        LocalizedText? label,
        AttributeDataType dataType,
        bool isRequired,
        IEnumerable<string>? allowedValues = null)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return CategoryErrors.AttributeKeyRequired;
        }

        string normalizedKey = key.Trim().ToLowerInvariant();
        if (normalizedKey.Length > MaxKeyLength)
        {
            return CategoryErrors.AttributeKeyRequired;
        }

        if (!AttributeKeyPattern().IsMatch(normalizedKey))
        {
            return CategoryErrors.InvalidAttributeKey;
        }

        if (label is null || !label.IsComplete)
        {
            return CategoryErrors.AttributeLabelRequired;
        }

        List<string> normalizedAllowed = [];
        if (dataType == AttributeDataType.Select)
        {
            if (allowedValues is not null)
            {
                HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
                foreach (string? value in allowedValues)
                {
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        continue;
                    }

                    string trimmed = value.Trim();
                    if (trimmed.Length <= MaxAllowedValueLength && seen.Add(trimmed))
                    {
                        normalizedAllowed.Add(trimmed);
                    }
                }
            }

            if (normalizedAllowed.Count == 0)
            {
                return CategoryErrors.SelectAllowedValuesRequired;
            }
        }

        return Result.Success(new AttributeDefinition(
            normalizedKey,
            label,
            dataType,
            isRequired,
            normalizedAllowed.AsReadOnly()));
    }

    public string? ValidateValue(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return IsRequired
                ? $"Mandatory attribute '{Key}' ({Label.En}) is required."
                : null;
        }

        string trimmed = rawValue.Trim();
        return DataType switch
        {
            AttributeDataType.Text => null,
            AttributeDataType.Number => decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out _)
                ? null
                : $"Attribute '{Key}' must be a valid number.",
            AttributeDataType.Boolean => bool.TryParse(trimmed, out _)
                ? null
                : $"Attribute '{Key}' must be 'true' or 'false'.",
            AttributeDataType.Select => AllowedValues.Contains(trimmed, StringComparer.OrdinalIgnoreCase)
                ? null
                : $"Attribute '{Key}' value '{trimmed}' is not one of the allowed values ({string.Join(", ", AllowedValues)}).",
            _ => $"Attribute '{Key}' has an unsupported data type.",
        };
    }

    public bool Equals(AttributeDefinition? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return string.Equals(Key, other.Key, StringComparison.Ordinal)
            && Equals(Label, other.Label)
            && DataType == other.DataType
            && IsRequired == other.IsRequired
            && AllowedValues.SequenceEqual(other.AllowedValues, StringComparer.Ordinal);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Key, StringComparer.Ordinal);
        hash.Add(Label);
        hash.Add(DataType);
        hash.Add(IsRequired);
        foreach (string allowed in AllowedValues)
        {
            hash.Add(allowed, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    [GeneratedRegex("^[a-z][a-z0-9_-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex AttributeKeyPattern();
}
