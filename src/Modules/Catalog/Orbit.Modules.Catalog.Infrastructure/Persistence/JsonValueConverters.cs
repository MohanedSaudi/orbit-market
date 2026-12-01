using System.Text.Json;

using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Infrastructure.Persistence;

internal static class JsonValueConverters
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public static readonly ValueConverter<AttributeTemplate, string> AttributeTemplateConverter = new(
        template => SerializeAttributeTemplate(template),
        json => DeserializeAttributeTemplate(json));

    public static readonly ValueComparer<AttributeTemplate> AttributeTemplateComparer = new(
        (left, right) => Equals(left, right),
        template => template.GetHashCode(),
        template => DeserializeAttributeTemplate(SerializeAttributeTemplate(template)));

    public static readonly ValueConverter<Dictionary<string, string>, string> StringDictionaryConverter = new(
        dict => JsonSerializer.Serialize(dict, SerializerOptions),
        json => DeserializeStringDictionary(json));

    public static readonly ValueComparer<Dictionary<string, string>> StringDictionaryComparer = new(
        (left, right) => DictionariesEqual(left, right),
        dict => GetDictionaryHashCode(dict),
        dict => dict.ToDictionary(StringComparer.Ordinal));

    private static string SerializeAttributeTemplate(AttributeTemplate template)
    {
        List<SerializedAttributeDefinition> items =
        [
            .. template.Definitions.Select(static d => new SerializedAttributeDefinition(
                d.Key,
                d.Label.Ar,
                d.Label.En,
                d.DataType,
                d.IsRequired,
                [.. d.AllowedValues])),
        ];

        return JsonSerializer.Serialize(items, SerializerOptions);
    }

    private static AttributeTemplate DeserializeAttributeTemplate(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return AttributeTemplate.Empty;
        }

        List<SerializedAttributeDefinition>? items =
            JsonSerializer.Deserialize<List<SerializedAttributeDefinition>>(json, SerializerOptions);
        if (items is null || items.Count == 0)
        {
            return AttributeTemplate.Empty;
        }

        List<AttributeDefinition> definitions = [];
        foreach (SerializedAttributeDefinition item in items)
        {
            LocalizedText label = LocalizedText.Create(item.LabelAr, item.LabelEn).Value;
            AttributeDefinition definition = AttributeDefinition.Create(
                item.Key,
                label,
                item.DataType,
                item.IsRequired,
                item.AllowedValues).Value;
            definitions.Add(definition);
        }

        return new AttributeTemplate(definitions.AsReadOnly());
    }

    private static Dictionary<string, string> DeserializeStringDictionary(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        Dictionary<string, string>? deserialized =
            JsonSerializer.Deserialize<Dictionary<string, string>>(json, SerializerOptions);
        return deserialized is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(deserialized, StringComparer.Ordinal);
    }

    private static bool DictionariesEqual(
        Dictionary<string, string>? left,
        Dictionary<string, string>? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null || left.Count != right.Count)
        {
            return false;
        }

        foreach ((string key, string value) in left)
        {
            if (!right.TryGetValue(key, out string? otherValue) ||
                !string.Equals(value, otherValue, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static int GetDictionaryHashCode(Dictionary<string, string> dict)
    {
        HashCode hash = new();
        foreach (string key in dict.Keys.Order(StringComparer.Ordinal))
        {
            hash.Add(key, StringComparer.Ordinal);
            hash.Add(dict[key], StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    private sealed record SerializedAttributeDefinition(
        string Key,
        string LabelAr,
        string LabelEn,
        AttributeDataType DataType,
        bool IsRequired,
        List<string> AllowedValues);
}
