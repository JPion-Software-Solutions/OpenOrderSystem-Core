using System;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

public class ProductGroup : IGroupable<ProductGroup, Product>
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int SortPriority { get; set; }

    /// <summary>
    /// Flags controlling the group's visibility.
    /// </summary>
    public ProductGroupFlags Flags { get; set; } = ProductGroupFlags.None;

    /// <summary>
    /// When this group was archived, or <see langword="null"/> while it is active.
    /// </summary>
    public DateTimeOffset? ArchivedUtc { get; set; }

    public Guid? ParentId { get; set; }
    public ProductGroup? Parent { get; set; }
    public ICollection<ProductGroup>? Children { get; set; }
    public ICollection<Product>? Members { get; set;}
}

[Flags]
public enum ProductGroupFlags
{
    None = 0,

    /// <summary>
    /// Hides the group, and everything in it, from customer-facing views. The flags of its products and
    /// child groups don't change, so clearing this brings back exactly what was visible before.
    /// </summary>
    Hidden = 1 << 0
}
