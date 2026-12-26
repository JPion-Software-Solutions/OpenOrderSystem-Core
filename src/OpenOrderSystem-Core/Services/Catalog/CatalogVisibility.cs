namespace OpenOrderSystem.Core.Services.Catalog;

/// <summary>
/// Which normally left-out items a variant, option or group lookup returns. Product lookups use
/// <see cref="ProductLocatorFlags.IncludeHidden"/> and <see cref="ProductLocatorFlags.IncludeArchived"/> instead.
/// </summary>
[Flags]
public enum CatalogVisibility
{
    /// <summary>Only what customers can see. Hidden and archived items are treated as not found.</summary>
    None = 0,

    /// <summary>Include hidden items, and items in a hidden category.</summary>
    IncludeHidden = 1 << 0,

    /// <summary>Include archived items.</summary>
    IncludeArchived = 1 << 1,
}
