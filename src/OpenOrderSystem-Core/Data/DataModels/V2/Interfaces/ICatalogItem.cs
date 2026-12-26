using System.ComponentModel.DataAnnotations.Schema;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;

/// <summary>
/// Something in the catalog that can be hidden, internal only or archived: a catalog item or a category.
/// </summary>
/// <remarks>
/// The "until" dates are active while they are in the future, so they expire without anything having to run. They are
/// converted to UTC when they are saved, so nothing that reads them has to convert anything.
/// </remarks>
public interface ICatalogEntry
{
    /// <summary>The "until" date of a status with no end.</summary>
    static readonly DateTimeOffset Permanent = new(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);

    Guid Id { get; }

    /// <summary>
    /// Until when it is left out of every ordering interface, staff ones included, or <see langword="null"/>.
    /// It still shows in the admin area.
    /// </summary>
    DateTimeOffset? HiddenUntilUtc { get; set; }

    /// <summary>
    /// Until when only staff can order it, or <see langword="null"/>. It becomes public when this passes.
    /// </summary>
    DateTimeOffset? InternalUntilUtc { get; set; }

    /// <summary>When it was archived (moved to the trash), or <see langword="null"/> while it is active.</summary>
    DateTimeOffset? ArchivedUtc { get; set; }

    /// <summary>Whether it is in the trash, so left out of everything but the trash itself.</summary>
    [NotMapped] bool IsArchived => ArchivedUtc is not null;

    /// <summary>
    /// Whether it is hidden from every ordering interface right now, staff ones included. Only looks at this entry's own
    /// date: something in a hidden category is hidden too, but this doesn't say so.
    /// </summary>
    /// <remarks>Can't be used in a database query. Compare <see cref="HiddenUntilUtc"/> there instead.</remarks>
    [NotMapped] bool IsHidden => HiddenUntilUtc is not null && HiddenUntilUtc > DateTimeOffset.UtcNow;

    /// <summary>
    /// Whether only staff can see and order it right now. Only looks at this entry's own date, not its category's.
    /// </summary>
    /// <remarks>Can't be used in a database query. Compare <see cref="InternalUntilUtc"/> there instead.</remarks>
    [NotMapped] bool IsInternal => InternalUntilUtc is not null && InternalUntilUtc > DateTimeOffset.UtcNow;
}

/// <summary>A catalog item: a product, variant or option.</summary>
public interface ICatalogItem : ICatalogEntry
{
    /// <summary>Until when it can't be ordered because it is out of stock, or <see langword="null"/>.</summary>
    DateTimeOffset? OutOfStockUntilUtc { get; set; }

    /// <summary>Whether it is out of stock right now, so nobody can order it.</summary>
    /// <remarks>Can't be used in a database query. Compare <see cref="OutOfStockUntilUtc"/> there instead.</remarks>
    [NotMapped] bool IsOutOfStock => OutOfStockUntilUtc is not null && OutOfStockUntilUtc > DateTimeOffset.UtcNow;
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
