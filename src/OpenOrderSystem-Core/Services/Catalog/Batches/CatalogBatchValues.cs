using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;

namespace OpenOrderSystem.Core.Services.Catalog.Batches;

/// <summary>Reads the status and tag values in a batch.</summary>
internal static partial class CatalogBatchValues
{
    public const string Permanent = "permanent";

    /// <summary>Reads a status, giving its end in UTC, or null for not set. Doesn't check whether it has passed.</summary>
    /// <returns>False if it isn't null, "permanent" or a date with an offset.</returns>
    public static bool TryReadStatus(JsonElement value, out DateTimeOffset? untilUtc)
    {
        untilUtc = null;
        if (value.ValueKind == JsonValueKind.Null) return true;
        if (value.ValueKind != JsonValueKind.String) return false;

        var text = value.GetString()!;
        if (text == Permanent)
        {
            untilUtc = ICatalogEntry.Permanent;
            return true;
        }

        // Without an offset .NET would use the server's time zone, which may not be the store's.
        if (!EndsWithOffset().IsMatch(text) || !value.TryGetDateTimeOffset(out var date)) return false;
        untilUtc = date.ToUniversalTime();
        return true;
    }

    /// <summary>
    /// Whether two ends of a status are the same moment. SQLite drops part of a second when it saves a date, so
    /// anything closer than that counts.
    /// </summary>
    public static bool SameStatus(DateTimeOffset? a, DateTimeOffset? b) =>
        a is null || b is null ? a is null && b is null : (a.Value - b.Value).Duration() < TimeSpan.FromSeconds(1);

    public static JsonElement WriteStatus(DateTimeOffset? untilUtc) => JsonSerializer.SerializeToElement(
        untilUtc is null ? null : untilUtc >= ICatalogEntry.Permanent ? Permanent : untilUtc.Value.ToString("O", CultureInfo.InvariantCulture));

    /// <summary>The opposite of <see cref="TryReadTag"/>.</summary>
    public static JsonElement WriteTag(bool exists, JsonElement? tagValue) => JsonSerializer.SerializeToElement(
        !exists ? null : tagValue is { } value ? new Dictionary<string, JsonElement> { ["value"] = value } : []);

    /// <summary>Reads a tag.</summary>
    /// <param name="exists">False when the item doesn't have the tag.</param>
    /// <param name="tagValue">The tag's own value, or null if it has none.</param>
    /// <returns>False if it isn't null or an object with nothing but an optional <c>value</c>.</returns>
    public static bool TryReadTag(JsonElement tag, out bool exists, out JsonElement? tagValue)
    {
        exists = tag.ValueKind == JsonValueKind.Object;
        tagValue = null;
        if (!exists) return tag.ValueKind == JsonValueKind.Null;

        foreach (var property in tag.EnumerateObject())
        {
            if (property.Name != "value") return false;
            tagValue = property.Value;
        }
        return true;
    }

    /// <summary>
    /// The entries of a tag's item list that name something added in the same batch: the type and key as written.
    /// </summary>
    public static IEnumerable<(string? Type, string? Key, bool HasId)> ItemKeys(JsonElement list) =>
        from item in list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToList() : []
        where item.ValueKind == JsonValueKind.Object && item.TryGetProperty("key", out _)
        select (Text(item, "type"), Text(item, "key"), item.TryGetProperty("id", out _));

    /// <summary>Replaces each <c>key</c> in a tag's item list with the ID that item was given.</summary>
    public static JsonElement ResolveItemKeys(JsonElement list, IReadOnlyDictionary<string, Guid> ids)
    {
        if (list.ValueKind != JsonValueKind.Array) return list;
        var items = JsonArray.Create(list)!;
        foreach (var item in items.OfType<JsonObject>())
            if (item["key"] is JsonValue key && key.TryGetValue(out string? name) && ids.TryGetValue(name, out var id))
            {
                item.Remove("key");
                item["id"] = id;
            }
        return JsonSerializer.SerializeToElement(items);
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"(Z|[+-]\d\d:\d\d)\z", RegexOptions.CultureInvariant)]
    private static partial Regex EndsWithOffset();
}
