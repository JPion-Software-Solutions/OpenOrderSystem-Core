using System.Text.Json.Serialization;

namespace OpenOrderSystem.Core.Services.Catalog.Dto;

public record CatalogGroupDto(
    Guid? Id,
    Guid? ParentId,
    string? Name,
    string? Description,
    int? SortPriority,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CatalogStatusDto? Status = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ArchivedUtc = null);
