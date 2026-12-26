using System;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

/// <summary>
/// A menu category. While it is hidden or internal only, so is everything in it, whatever their own statuses say.
/// Showing it again brings back exactly what was visible before.
/// </summary>
public class ProductGroup : IGroupable<ProductGroup, Product>, ICatalogEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int SortPriority { get; set; }

    /// <inheritdoc />
    public DateTimeOffset? HiddenUntilUtc { get; set; }

    /// <inheritdoc />
    public DateTimeOffset? InternalUntilUtc { get; set; }

    /// <summary>
    /// When this group was archived, or <see langword="null"/> while it is active.
    /// </summary>
    public DateTimeOffset? ArchivedUtc { get; set; }

    public Guid? ParentId { get; set; }
    public ProductGroup? Parent { get; set; }
    public ICollection<ProductGroup>? Children { get; set; }
    public ICollection<Product>? Members { get; set;}
}
