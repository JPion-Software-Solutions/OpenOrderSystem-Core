// OpenOrderSystem.Core/Ui/Staff/Dashboard/Catalog/CatalogBatchDescriber.cs

using System.Globalization;
using System.Text.Json;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;
using OpenOrderSystem.Core.Services.Catalog.Tags;
using EntryType = OpenOrderSystem.Core.Services.Catalog.Batches.CatalogBatchEntryType;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Catalog;

/// <summary>Puts a batch into words. Works on an invalid batch too, since the review dialog shows those with their problems.</summary>
/// <param name="names">Names by ID, from <see cref="Services.Catalog.Interfaces.ICatalogManager.GetBatchNames"/>.</param>
/// <param name="zone">The store's time zone.</param>
internal sealed class CatalogBatchDescriber(
    CatalogBatch batch, IReadOnlyDictionary<Guid, string> names, ICatalogTagRegistry tags, TimeZoneInfo zone, CultureInfo culture)
{
    private const string None = "None";
    private const string Unknown = "Unknown item";

    /// <summary>Field names that don't read well when they are just split into words.</summary>
    private static readonly Dictionary<string, string> Labels = new()
    {
        ["CoverMediaId"] = "Cover photo", ["AlbumId"] = "Album", ["ParentId"] = "Parent category", ["Sku"] = "SKU",
        ["PriceDelta"] = "Price difference", ["PriceDeltaOverride"] = "Price difference on this product",
        ["DefaultState"] = "Comes with the product", ["IsArchived"] = "In the Trash", ["MaxSelections"] = "Most that can be chosen",
        ["SortPriority"] = "Sort order", ["InternalOnly"] = "Staff only", ["OutOfStock"] = "Sold out",
        [CatalogBatchRelations.ParentKey] = "Parent category", [CatalogBatchRelations.ProductKey] = "Product",
        [CatalogBatchRelations.OptionKey] = "Option"
    };

    public IReadOnlyList<BatchEntryPreviewDto> Describe()
    {
        var entries = new List<BatchEntryPreviewDto>();
        foreach (var (i, entry) in (batch.Add ?? []).Index())
        {
            if (entry is null) continue;
            entries.Add(Entry(entry, entry.Type, $"add[{i}]", "Add"));
            foreach (var (n, variant) in (entry.Variants ?? []).Index())
                if (variant is not null) entries.Add(Entry(variant, EntryType.Variant, $"add[{i}].variants[{n}]", "Add", entry));
            foreach (var (n, option) in (entry.Options ?? []).Index())
                if (option is not null) entries.Add(Entry(option, EntryType.ProductOption, $"add[{i}].options[{n}]", "Add", entry));
        }
        foreach (var (i, entry) in (batch.Update ?? []).Index())
            if (entry is not null) entries.Add(Entry(entry, entry.Type, $"update[{i}]", "Change"));
        foreach (var (i, entry) in (batch.Remove ?? []).Index())
            if (entry is not null) entries.Add(Entry(entry, entry.Type, $"remove[{i}]", "Remove"));
        return entries;
    }

    private BatchEntryPreviewDto Entry(CatalogBatchEntry entry, EntryType? type, string path, string action, CatalogBatchEntry? product = null)
    {
        var isNew = action == "Add";
        var changes = new List<BatchChangePreviewDto>();
        void Include(Dictionary<string, CatalogBatchChange>? section, Func<string, string> label, Func<string, JsonElement, string> text)
        {
            foreach (var (name, change) in section ?? [])
                if (change is not null) changes.Add(new(label(name), isNew ? null : text(name, change.Previous), text(name, change.New)));
        }

        Include(entry.Values, name => FieldLabel(name, type), (name, value) => Field(type, name, value));
        foreach (var (relation, key) in entry.Relations ?? [])
            // The title already says what a new variant or option link belongs to.
            if (relation is not (CatalogBatchRelations.ProductKey or CatalogBatchRelations.OptionKey))
                changes.Add(new(FieldLabel(relation, type), null, NameOfKey(key)));
        Include(entry.Status, name => FieldLabel(name, type), (_, value) => Status(value));
        Include(entry.Tags, key => tags.TryGet(key, out var tag) ? tag.DisplayName : key, (_, value) => Tag(value));
        Include(entry.Metadata, key => key, (_, value) => Raw(value));
        return new(path, action, Title(entry, type, isNew, product), changes);
    }

    private string Title(CatalogBatchEntry entry, EntryType? type, bool isNew, CatalogBatchEntry? parent)
    {
        string Product() => parent is not null ? NewName(parent) : NameOf(entry.ProductId, entry, CatalogBatchRelations.ProductKey);
        if (type == EntryType.ProductOption) return $"{Product()}: {NameOf(entry.OptionId, entry, CatalogBatchRelations.OptionKey)}";
        if (!isNew) return NameOf(entry.Id);
        return type == EntryType.Variant ? $"{Product()} ({NewName(entry)})" : NewName(entry);
    }

    private string NameOf(Guid? id) => id is { } known && names.TryGetValue(known, out var name) ? name : Unknown;

    private string NameOf(Guid? id, CatalogBatchEntry entry, string relation) =>
        id is null && entry.Relations?.GetValueOrDefault(relation) is { } key ? NameOfKey(key) : NameOf(id);

    private string NameOfKey(string key) =>
        (batch.Add ?? []).Where(e => e is not null).SelectMany(e => (e.Variants ?? []).Prepend(e))
        .FirstOrDefault(e => e?.Key == key) is { } added ? NewName(added) : Unknown;

    private static string NewName(CatalogBatchEntry entry) =>
        entry.Values?.GetValueOrDefault("Name")?.New is { ValueKind: JsonValueKind.String } name ? name.GetString()! : "Unnamed";

    private static string FieldLabel(string name, EntryType? type)
    {
        if (name is "GroupId" or CatalogBatchRelations.GroupKey) return type == EntryType.Product ? "Category" : "Group";
        if (Labels.TryGetValue(name, out var label)) return label;
        // "StrikePrice" becomes "Strike price".
        return string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? $" {char.ToLowerInvariant(c)}" : c.ToString()));
    }

    private string Field(EntryType? type, string name, JsonElement value)
    {
        if (type is null || !CatalogBatchFields.For(type.Value).TryGetValue(name, out var field) || value.ValueKind == JsonValueKind.Undefined
            || CatalogBatchFields.CheckKind(field.Kind, value) is not null)
            return Raw(value);
        return CatalogBatchFields.Read(field.Kind, value) switch
        {
            null => None,
            decimal amount => amount.ToString("0.00##", culture),
            Guid id => NameOf(id),
            bool yes => yes ? "Yes" : "No",
            Variant.BarcodeRecord barcode => barcode.Code,
            string { Length: 0 } => None,
            var other => Convert.ToString(other, culture) ?? None
        };
    }

    private string Status(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Undefined || !CatalogBatchValues.TryReadStatus(value, out var until)) return Raw(value);
        if (until is not { } end) return "No";
        return end >= ICatalogEntry.Permanent ? "Yes" : $"Until {TimeZoneInfo.ConvertTime(end, zone).ToString("g", culture)}";
    }

    private static string Tag(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Undefined || !CatalogBatchValues.TryReadTag(value, out var exists, out var content)) return Raw(value);
        if (!exists) return "No";
        if (content is not { } held) return "Yes";
        return held.ValueKind == JsonValueKind.Array ? $"{held.GetArrayLength()} item{(held.GetArrayLength() == 1 ? "" : "s")}" : Raw(held);
    }

    private static string Raw(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => None,
        JsonValueKind.String => value.GetString()!,
        _ => value.GetRawText()
    };
}
