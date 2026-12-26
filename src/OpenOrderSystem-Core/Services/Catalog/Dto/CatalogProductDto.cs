using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenOrderSystem.Core.Services.Catalog.Dto;

// Fields added since the first snapshots were written are left out of the JSON when null, so an unchanged product
// still hashes the same as its existing snapshot. The other catalog DTOs do the same.
public record CatalogProductDto(
    Guid? Id,
    string? Name,
    string? Description,
    string? Keywords,
    IReadOnlyDictionary<string, JsonElement>? Metadata,
    ICollection<CatalogVariantDto>? Variants,
    ICollection<CatalogProductOptionDto>? Options,
    CatalogMediaDto? CoverMedia,
    CatalogGroupDto? MediaAlbum,
    CatalogGroupDto? CatalogProductGroup,
    CatalogProductSnapshotDto? CurrentSnapshot = null,
    bool? IsArchived = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CatalogStatusDto? Status = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyCollection<CatalogTagDto>? Tags = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ArchivedUtc = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HiddenByGroup = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? InternalByGroup = null);
