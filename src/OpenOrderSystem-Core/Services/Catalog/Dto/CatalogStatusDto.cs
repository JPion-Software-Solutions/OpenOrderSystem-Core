using System.Text.Json;
using System.Text.Json.Serialization;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;

namespace OpenOrderSystem.Core.Services.Catalog.Dto;

/// <summary>
/// An item's own statuses. Each is <see langword="null"/> unless it is active right now, so expired ones never show up.
/// </summary>
/// <param name="OutOfStock">Never set on a category.</param>
public record CatalogStatusDto(
    CatalogStatusPeriod? Hidden = null,
    CatalogStatusPeriod? InternalOnly = null,
    CatalogStatusPeriod? OutOfStock = null);

/// <summary>How long a status lasts.</summary>
/// <param name="Until">When it ends. Don't show this when <see cref="IsPermanent"/> is true.</param>
public record CatalogStatusPeriod(DateTimeOffset Until)
{
    /// <summary>A status that lasts until someone changes it.</summary>
    public static CatalogStatusPeriod Permanent { get; } = new(ICatalogEntry.Permanent);

    public bool IsPermanent => Until >= ICatalogEntry.Permanent;
}

/// <summary>A tag on a product, variant or option.</summary>
/// <param name="Value">
/// The tag's value, if it has one. For a <see cref="Tags.CatalogTagValueType.Items"/> tag this is a list of
/// <see cref="CatalogItemRef"/>.
/// </param>
public record CatalogTagDto(
    string Key,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Value = null);

/// <summary>Points at one product, variant or option.</summary>
public record CatalogItemRef(CatalogItemType Type, Guid Id);
