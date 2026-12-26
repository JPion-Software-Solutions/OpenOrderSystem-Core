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
        }
    };

    private static readonly JsonSerializerOptions BarcodeJson = new()
    {
        PropertyNameCaseInsensitive = true,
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

    public static Variant.BarcodeRecord? ToBarcode(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;
        try
        {
            var barcode = value.Deserialize<Variant.BarcodeRecord>(BarcodeJson);
            return string.IsNullOrWhiteSpace(barcode?.Code) ? null : barcode;
        }
        catch (JsonException) { return null; }
    }

    public static ProductOptionDefaultState? ToDefaultState(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && Enum.GetNames<ProductOptionDefaultState>().Contains(value.GetString())
            ? Enum.Parse<ProductOptionDefaultState>(value.GetString()!)
            : null;
}
