using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenOrderSystem.Core.Services.Catalog.Batches;

/// <summary>
/// A set of catalog changes that are applied together, all or nothing. Read and write it with
/// <see cref="CatalogBatchJson"/>, and check it with <see cref="CatalogBatchValidator"/> before using it.
/// </summary>
public sealed record CatalogBatch
{
    /// <summary>The only format version there is so far.</summary>
    public const int CurrentVersion = 1;

    public int Version { get; init; }

    public DateTimeOffset? Created { get; init; }

    /// <summary>Changes to things already in the catalog, including restoring them from the trash.</summary>
    public List<CatalogBatchEntry>? Update { get; init; }

    /// <summary>New things. They are added before anything else happens.</summary>
    public List<CatalogBatchEntry>? Add { get; init; }

    /// <summary>Things to archive. Option links are really removed.</summary>
    public List<CatalogBatchEntry>? Remove { get; init; }
}

/// <summary>What a <see cref="CatalogBatchEntry"/> is about.</summary>
public enum CatalogBatchEntryType
{
    Product,
    Variant,
    Option,

    /// <summary>The link between a product and an option.</summary>
    ProductOption,

    /// <summary>A product group.</summary>
    Category,

    /// <summary>Can be added and updated, but not removed, since there is no trash for it.</summary>
    OptionGroup
}

/// <summary>One thing a batch updates, adds or removes.</summary>
public sealed record CatalogBatchEntry
{
    /// <summary>Required, except on the variants and options nested in a new product.</summary>
    public CatalogBatchEntryType? Type { get; init; }

    /// <summary>What to update or remove. Ignored on an add, and never used by option links.</summary>
    public Guid? Id { get; init; }

    /// <summary>The product of an option link, or of a variant being added to an existing product.</summary>
    public Guid? ProductId { get; init; }

    /// <summary>The option of an option link.</summary>
    public Guid? OptionId { get; init; }

    /// <summary>A name for something being added, so the rest of this batch can refer to it before it has an ID.</summary>
    public string? Key { get; init; }

    /// <summary>What the entry does, for people. Not read when the batch is applied.</summary>
    public string? Summary { get; init; }

    /// <summary>Links to things this batch adds, by <see cref="Key"/>. See <see cref="CatalogBatchRelations"/>.</summary>
    public Dictionary<string, string>? Relations { get; init; }

    /// <summary>The fields that change. Fields that aren't listed stay as they are.</summary>
    public Dictionary<string, CatalogBatchChange>? Values { get; init; }

    /// <summary>
    /// The statuses that change, by <see cref="CatalogStatus"/> name. Each value is an end date with an offset,
    /// "permanent", or null for not set.
    /// </summary>
    public Dictionary<string, CatalogBatchChange>? Status { get; init; }

    /// <summary>
    /// The tags that change, by key. Each value is null for no tag, or an object with an optional <c>value</c>.
    /// </summary>
    public Dictionary<string, CatalogBatchChange>? Tags { get; init; }

    /// <summary>The metadata that changes, by key. A null <see cref="CatalogBatchChange.New"/> removes the key.</summary>
    public Dictionary<string, CatalogBatchChange>? Metadata { get; init; }

    /// <summary>The variants of a new product.</summary>
    public List<CatalogBatchEntry>? Variants { get; init; }

    /// <summary>The option links of a new product.</summary>
    public List<CatalogBatchEntry>? Options { get; init; }
}

/// <summary>
/// One change. Both sides are <see cref="JsonValueKind.Undefined"/> when the file leaves them out, which is not the
/// same as null.
/// </summary>
public sealed record CatalogBatchChange
{
    /// <summary>What the value has to be for the batch to apply. Ignored on an add.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement Previous { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement New { get; init; }
}

/// <summary>The names used in <see cref="CatalogBatchEntry.Relations"/>.</summary>
public static class CatalogBatchRelations
{
    /// <summary>A product's category, or an option's group.</summary>
    public const string GroupKey = "GroupKey";

    /// <summary>A category's parent.</summary>
    public const string ParentKey = "ParentKey";

    /// <summary>The product of a new variant or option link.</summary>
    public const string ProductKey = "ProductKey";

    /// <summary>The option of a new option link.</summary>
    public const string OptionKey = "OptionKey";
}
