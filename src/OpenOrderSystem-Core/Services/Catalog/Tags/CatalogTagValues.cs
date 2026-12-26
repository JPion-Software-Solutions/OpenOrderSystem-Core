using System.Text.Json;
using System.Text.Json.Serialization;
using OpenOrderSystem.Core.Services.Catalog.Dto;

namespace OpenOrderSystem.Core.Services.Catalog.Tags;

/// <summary>Checks and converts tag values.</summary>
public static class CatalogTagValues
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    /// <summary>The value for a <see cref="CatalogTagValueType.Items"/> tag.</summary>
    public static JsonElement FromItems(IEnumerable<CatalogItemRef> items) => JsonSerializer.SerializeToElement(items.ToList(), Json);

    /// <summary>
    /// The items in a <see cref="CatalogTagValueType.Items"/> value, without duplicates, or <see langword="null"/> if
    /// it isn't a list of them.
    /// </summary>
    public static IReadOnlyList<CatalogItemRef>? ToItems(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array) return null;
        try
        {
            var items = value.Deserialize<List<CatalogItemRef?>>(Json)!;
            return items.All(i => i is { Type: CatalogItemType.Product or CatalogItemType.Variant or CatalogItemType.Option } && i.Id != Guid.Empty)
                ? items.OfType<CatalogItemRef>().Distinct().ToList()
                : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// What's wrong with a value for this tag, or <see langword="null"/> if nothing is. Doesn't check that the items in
    /// a list exist.
    /// </summary>
    internal static string? Validate(CatalogTagDescriptor tag, JsonElement? value)
    {
        if (!HasValue(value))
            return tag.ValueRequired ? $"The tag '{tag.Key}' needs a value." : null;

        return tag.ValueType switch
        {
            CatalogTagValueType.None => $"The tag '{tag.Key}' doesn't take a value.",
            CatalogTagValueType.Text when value!.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.Value.GetString())
                => $"The value of the tag '{tag.Key}' must be text.",
            CatalogTagValueType.Number when value!.Value.ValueKind != JsonValueKind.Number => $"The value of the tag '{tag.Key}' must be a number.",
            CatalogTagValueType.Items when ToItems(value!.Value) is not { Count: > 0 } => $"The value of the tag '{tag.Key}' must be a list of catalog items.",
            _ => null
        };
    }

    internal static bool HasValue(JsonElement? value) =>
        value is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) };

    /// <summary>Reads a stored value. Invalid JSON reads as no value.</summary>
    internal static JsonElement? Parse(string? json)
    {
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<JsonElement>(json); }
        catch (JsonException) { return null; }
    }
}
