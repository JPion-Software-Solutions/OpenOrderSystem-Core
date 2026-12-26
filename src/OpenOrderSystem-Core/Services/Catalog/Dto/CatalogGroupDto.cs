using System.Text.Json.Serialization;

namespace OpenOrderSystem.Core.Services.Catalog.Dto;

/// <param name="MaxSelections">Option groups only: how many of the options can be on one item. Null for any number.</param>
public record CatalogGroupDto(
    Guid? Id,
    Guid? ParentId,
    string? Name,
    string? Description,
    int? SortPriority,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CatalogStatusDto? Status = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ArchivedUtc = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxSelections = null);
