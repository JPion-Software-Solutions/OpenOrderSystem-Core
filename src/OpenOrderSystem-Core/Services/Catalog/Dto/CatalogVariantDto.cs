using System.Text.Json;
using System.Text.Json.Serialization;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

namespace OpenOrderSystem.Core.Services.Catalog.Dto;

public record CatalogVariantDto(
    Guid? Id,
    Guid? GroupId,
    Guid? ProductId,
    string? Name,
    decimal? Price,
    decimal? StrikePrice,
    decimal? Cost,
    string? Sku,
    Variant.BarcodeRecord? Barcode,
    IReadOnlyDictionary<string, JsonElement>? Metadata,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CatalogStatusDto? Status = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyCollection<CatalogTagDto>? Tags = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ArchivedUtc = null);
