namespace OpenOrderSystem.Core.Services.Catalog;

/// <summary>
/// Which normally left-out items a variant, option or group lookup returns. Product lookups use
/// the flags with the same names on <see cref="ProductLocatorFlags"/> instead.
/// </summary>
[Flags]
public enum CatalogVisibility
{
    /// <summary>Only what customers can see. Hidden, internal-only and archived items are treated as not found.</summary>
    None = 0,

    /// <summary>Include hidden items, and items in a hidden category.</summary>
    IncludeHidden = 1 << 0,

    /// <summary>Include archived items.</summary>
    IncludeArchived = 1 << 1,

    /// <summary>
    /// Include internal-only items, and items in an internal-only category. Only for staff interfaces: decide it from
    /// who is asking, never from what a client sends.
    /// </summary>
    IncludeInternal = 1 << 2,
}
