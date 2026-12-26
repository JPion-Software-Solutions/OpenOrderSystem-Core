using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenOrderSystem.Core.Services.Catalog.Dto;

public record CatalogOptionDto(
    Guid? Id,
    Guid? GroupId,
    string? Name,
    decimal? PriceDelta,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CatalogStatusDto? Status = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, JsonElement>? Metadata = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyCollection<CatalogTagDto>? Tags = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ArchivedUtc = null);
