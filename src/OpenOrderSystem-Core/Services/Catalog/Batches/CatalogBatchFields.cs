using System.Text.Json;
using System.Text.Json.Serialization;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using EntryType = OpenOrderSystem.Core.Services.Catalog.Batches.CatalogBatchEntryType;

namespace OpenOrderSystem.Core.Services.Catalog.Batches;

internal enum CatalogBatchFieldKind { Text, Money, Integer, Id, Barcode, DefaultState, Archived }

/// <param name="Clearable">Whether it can be set to null.</param>
/// <param name="Required">Whether an add has to set it.</param>
internal sealed record CatalogBatchField(CatalogBatchFieldKind Kind, bool Clearable = true, bool Required = false, int? MaxLength = null, decimal? Min = null);

/// <summary>The fields <see cref="CatalogBatchEntry.Values"/> can hold for each type of entry.</summary>
internal static class CatalogBatchFields
{
    public const string IsArchived = "IsArchived";

    private static readonly CatalogBatchField Text = new(CatalogBatchFieldKind.Text);
    private static readonly CatalogBatchField Name = new(CatalogBatchFieldKind.Text, Clearable: false, Required: true);
    private static readonly CatalogBatchField Money = new(CatalogBatchFieldKind.Money);
    private static readonly CatalogBatchField Id = new(CatalogBatchFieldKind.Id);
    private static readonly CatalogBatchField Archived = new(CatalogBatchFieldKind.Archived, Clearable: false);

    private static readonly Dictionary<EntryType, Dictionary<string, CatalogBatchField>> ByType = new()
    {
        [EntryType.Product] = new()
        {
            ["Name"] = Name, ["Description"] = Text, ["Keywords"] = Text, ["CoverMediaId"] = Id, ["AlbumId"] = Id,
            ["GroupId"] = Id, [IsArchived] = Archived
        },
        [EntryType.Variant] = new()
        {
            ["Name"] = Name, ["Price"] = Money with { Clearable = false, Required = true, Min = 0 }, ["StrikePrice"] = Money,
            ["Cost"] = Money, ["Sku"] = Text, ["Barcode"] = new(CatalogBatchFieldKind.Barcode), ["GroupId"] = Id,
            [IsArchived] = Archived
        },
        [EntryType.Option] = new()
        {
            ["Name"] = Name with { MaxLength = 40 }, ["PriceDelta"] = Money with { Clearable = false }, ["GroupId"] = Id,
            [IsArchived] = Archived
        },
        [EntryType.ProductOption] = new()
        {
            ["DefaultState"] = new(CatalogBatchFieldKind.DefaultState, Clearable: false), ["PriceDeltaOverride"] = Money
        },
        [EntryType.Category] = new()
        {
            ["Name"] = Name, ["Description"] = Text, ["ParentId"] = Id,
            ["SortPriority"] = new(CatalogBatchFieldKind.Integer, Clearable: false), [IsArchived] = Archived
        },
        [EntryType.OptionGroup] = new()
        {
            ["Name"] = Name, ["Description"] = Text, ["SortPriority"] = new(CatalogBatchFieldKind.Integer, Clearable: false),
            ["MaxSelections"] = new(CatalogBatchFieldKind.Integer, Min: 1)
        }
    };

    private static readonly JsonSerializerOptions ValueJson = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static IReadOnlyDictionary<string, CatalogBatchField> For(EntryType type) => ByType[type];

    /// <summary>What's wrong with a value's type, or null if nothing is. Null values are always fine here.</summary>
    public static string? CheckKind(CatalogBatchFieldKind kind, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        return kind switch
        {
            CatalogBatchFieldKind.Text when value.ValueKind != JsonValueKind.String => "This must be text.",
            CatalogBatchFieldKind.Money when value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out _) => "This must be an amount.",
            CatalogBatchFieldKind.Integer when value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out _) => "This must be a whole number.",
            CatalogBatchFieldKind.Id when value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out var id) || id == Guid.Empty => "This must be an ID.",
            CatalogBatchFieldKind.Barcode when ToBarcode(value) is null => "This must be a barcode, with a symbology and a code.",
            CatalogBatchFieldKind.DefaultState when ToDefaultState(value) is null =>
                $"This must be one of: {string.Join(", ", Enum.GetNames<ProductOptionDefaultState>())}.",
            CatalogBatchFieldKind.Archived when value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) => "This must be true or false.",
            _ => null
        };
    }

    /// <summary>Reads a value that <see cref="CheckKind"/> accepted, so it can be compared with <see cref="Get"/>.</summary>
    public static object? Read(CatalogBatchFieldKind kind, JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : kind switch
    {
        CatalogBatchFieldKind.Text => value.GetString(),
        CatalogBatchFieldKind.Money => value.GetDecimal(),
        CatalogBatchFieldKind.Integer => value.GetInt32(),
        CatalogBatchFieldKind.Id => value.GetGuid(),
        CatalogBatchFieldKind.Barcode => ToBarcode(value),
        CatalogBatchFieldKind.DefaultState => ToDefaultState(value),
        CatalogBatchFieldKind.Archived => value.GetBoolean(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>The opposite of <see cref="Read"/>.</summary>
    public static JsonElement Write(object? value) => JsonSerializer.SerializeToElement(value, ValueJson);

    /// <summary>A field's value now. <see cref="IsArchived"/> isn't included.</summary>
    public static object? Get(object entity, string field) => (entity, field) switch
    {
        (Product p, "Name") => p.Name,
        (Product p, "Description") => p.Description,
        (Product p, "Keywords") => p.Keywords,
        (Product p, "CoverMediaId") => p.CoverMediaId,
        (Product p, "AlbumId") => p.AlbumId,
        (Product p, "GroupId") => p.GroupId,
        (Variant v, "Name") => v.Name,
        (Variant v, "Price") => v.Price,
        (Variant v, "StrikePrice") => v.StrikePrice,
        (Variant v, "Cost") => v.Cost,
        (Variant v, "Sku") => v.Sku,
        (Variant v, "Barcode") => v.Barcode,
        (Variant v, "GroupId") => v.GroupId,
        (Option o, "Name") => o.Name,
        (Option o, "PriceDelta") => o.PriceDelta,
        (Option o, "GroupId") => o.GroupId,
        (ProductOption l, "DefaultState") => l.DefaultState,
        (ProductOption l, "PriceDeltaOverride") => l.PriceDeltaOverride,
        (ProductGroup g, "Name") => g.Name,
        // Groups store "no description" as blank.
        (ProductGroup g, "Description") => g.Description.Length == 0 ? null : g.Description,
        (ProductGroup g, "ParentId") => g.ParentId,
        (ProductGroup g, "SortPriority") => g.SortPriority,
        (OptionGroup g, "Name") => g.Name,
        (OptionGroup g, "Description") => g.Description.Length == 0 ? null : g.Description,
        (OptionGroup g, "SortPriority") => g.SortPriority,
        (OptionGroup g, "MaxSelections") => g.MaxSelections,
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, null)
    };

    /// <summary>Sets a field to a value from <see cref="Read"/>.</summary>
    public static void Set(object entity, string field, object? value)
    {
        switch (entity, field)
        {
            case (Product p, "Name"): p.Name = (string)value!; break;
            case (Product p, "Description"): p.Description = (string?)value; break;
            case (Product p, "Keywords"): p.Keywords = (string?)value; break;
            case (Product p, "CoverMediaId"): p.CoverMediaId = (Guid?)value; break;
            case (Product p, "AlbumId"): p.AlbumId = (Guid?)value; break;
            case (Product p, "GroupId"): p.GroupId = (Guid?)value; break;
            case (Variant v, "Name"): v.Name = (string)value!; break;
            case (Variant v, "Price"): v.Price = (decimal)value!; break;
            case (Variant v, "StrikePrice"): v.StrikePrice = (decimal?)value; break;
            case (Variant v, "Cost"): v.Cost = (decimal?)value; break;
            case (Variant v, "Sku"): v.Sku = (string?)value; break;
            case (Variant v, "Barcode"): v.Barcode = (Variant.BarcodeRecord?)value; break;
            case (Variant v, "GroupId"): v.GroupId = (Guid?)value; break;
            case (Option o, "Name"): o.Name = (string)value!; break;
            case (Option o, "PriceDelta"): o.PriceDelta = (decimal)value!; break;
            case (Option o, "GroupId"): o.GroupId = (Guid?)value; break;
            case (ProductOption l, "DefaultState"): l.DefaultState = (ProductOptionDefaultState)value!; break;
            case (ProductOption l, "PriceDeltaOverride"): l.PriceDeltaOverride = (decimal?)value; break;
            case (ProductGroup g, "Name"): g.Name = (string)value!; break;
            case (ProductGroup g, "Description"): g.Description = (string?)value ?? string.Empty; break;
            case (ProductGroup g, "ParentId"): g.ParentId = (Guid?)value; break;
            case (ProductGroup g, "SortPriority"): g.SortPriority = (int)value!; break;
            case (OptionGroup g, "Name"): g.Name = (string)value!; break;
            case (OptionGroup g, "Description"): g.Description = (string?)value ?? string.Empty; break;
            case (OptionGroup g, "SortPriority"): g.SortPriority = (int)value!; break;
            case (OptionGroup g, "MaxSelections"): g.MaxSelections = (int?)value; break;
            default: throw new ArgumentOutOfRangeException(nameof(field), field, null);
        }
    }

    public static Variant.BarcodeRecord? ToBarcode(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;
        try
        {
            var barcode = value.Deserialize<Variant.BarcodeRecord>(ValueJson);
            return string.IsNullOrWhiteSpace(barcode?.Code) ? null : barcode;
        }
        catch (JsonException) { return null; }
    }

    public static ProductOptionDefaultState? ToDefaultState(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && Enum.GetNames<ProductOptionDefaultState>().Contains(value.GetString())
            ? Enum.Parse<ProductOptionDefaultState>(value.GetString()!)
            : null;
}
