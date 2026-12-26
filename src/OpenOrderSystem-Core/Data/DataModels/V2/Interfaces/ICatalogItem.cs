using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;

/// <summary>
/// Something in the catalog that can be hidden, internal only or archived: a catalog item or a category.
/// </summary>
/// <remarks>
/// The "until" dates are active while they are in the future (see <see cref="CatalogStatusTime"/>), so they expire
/// without anything having to run. Always store them in UTC.
/// </remarks>
public interface ICatalogEntry
{
    Guid Id { get; }

    /// <summary>
    /// Until when it is left out of every ordering interface, staff ones included, or <see langword="null"/>.
    /// It still shows in the admin area.
    /// </summary>
    DateTimeOffset? HiddenUntil { get; set; }

    /// <summary>
    /// Until when only staff can order it, or <see langword="null"/>. It becomes public when this passes.
    /// </summary>
    DateTimeOffset? InternalUntil { get; set; }

    /// <summary>When it was archived (moved to the trash), or <see langword="null"/> while it is active.</summary>
    DateTimeOffset? ArchivedUtc { get; set; }
}

/// <summary>A catalog item: a product, variant or option.</summary>
public interface ICatalogItem : ICatalogEntry
{
    /// <summary>Until when it can't be ordered because it is out of stock, or <see langword="null"/>.</summary>
    DateTimeOffset? OutOfStockUntil { get; set; }
}

/// <summary>A catalog item with its tags.</summary>
public interface ICatalogItem<TTag> : ICatalogItem where TTag : CatalogTag, new()
{
    /// <summary>
    /// What code should do with this item. Tags drive behavior; information about the item is metadata
    /// (see <see cref="CatalogTag"/>).
    /// </summary>
    List<TTag> Tags { get; }
}
