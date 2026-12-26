using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

public class Option : IGroupMember<OptionGroup, Option>
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Customer-facing display label. Keep short for UI (e.g., &lt;= 40 chars).
    /// Examples: "Pepperoni", "Extra Cheese", "No Onion".
    /// </summary>
    [MaxLength(40)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Price adjustment applied when selected. Default is 0.
    /// </summary>
    public decimal PriceDelta { get; set; }

    /// <summary>
    /// Flags controlling availability/visibility and other option behaviors.
    /// </summary>
    public OptionFlags Flags { get; set; } = OptionFlags.None;

    /// <summary>
    /// When this option was archived, or <see langword="null"/> while it is active.
    /// </summary>
    public DateTimeOffset? ArchivedUtc { get; set; }

    /// <summary>
    /// JSON storage for <see cref="Metadata"/>. Write it with <see cref="SetMetadata"/> and <see cref="RemoveMetadata"/>.
    /// </summary>
    public string? MetadataJson { get; set; }

    /// <summary>
    /// Arbitrary extension metadata for this option. Empty when there is none, or the stored JSON is invalid.
    /// </summary>
    [NotMapped]
    public IReadOnlyDictionary<string, JsonElement> Metadata => ReadMetadata();

    public Guid? GroupId { get; set;}
    public OptionGroup? Group { get; set;}

    /// <summary>
    /// Sets a metadata key to the specified JSON value.
    /// </summary>
    public void SetMetadata(string key, JsonElement value)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Metadata key cannot be null/empty.", nameof(key));

        var metadata = ReadMetadata();
        metadata[key] = value;
        MetadataJson = JsonSerializer.Serialize(metadata);
    }

    /// <summary>
    /// Removes a metadata key if present.
    /// </summary>
    public bool RemoveMetadata(string key)
    {
        var metadata = ReadMetadata();
        if (!metadata.Remove(key)) return false;

        MetadataJson = metadata.Count == 0 ? null : JsonSerializer.Serialize(metadata);
        return true;
    }

    private Dictionary<string, JsonElement> ReadMetadata()
    {
        if (string.IsNullOrWhiteSpace(MetadataJson)) return [];
        try { return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(MetadataJson) ?? []; }
        catch (JsonException) { return []; }
    }
}

[Flags]
public enum OptionFlags
{
    None = 0,

    /// <summary>
    /// Option is temporarily unavailable and cannot be selected.
    /// </summary>
    OutOfStock = 1 << 0,

    /// <summary>
    /// Option is hidden from customers but may be visible to staff/admin tools.
    /// </summary>
    Hidden = 1 << 1,

    /// <summary>
    /// Option is disabled/retired and cannot be selected.
    /// </summary>
    Disabled = 1 << 2
}
