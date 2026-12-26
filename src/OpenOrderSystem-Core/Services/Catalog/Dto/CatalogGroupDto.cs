using System.Text.Json.Serialization;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

namespace OpenOrderSystem.Core.Services.Catalog.Dto;

public record CatalogGroupDto(
    Guid? Id,
    Guid? ParentId,
    string? Name,
    string? Description,
    int? SortPriority,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProductGroupFlags? Flags = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ArchivedUtc = null);
