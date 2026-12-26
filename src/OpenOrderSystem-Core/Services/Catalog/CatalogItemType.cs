namespace OpenOrderSystem.Core.Services.Catalog;

/// <summary>
/// The kinds of catalog item. Combine them only where a set is asked for, such as
/// <see cref="Tags.CatalogTagAttribute.AppliesTo"/>.
/// </summary>
[Flags]
public enum CatalogItemType
{
    Product = 1 << 0,
    Variant = 1 << 1,
    Option = 1 << 2,

    Any = Product | Variant | Option
}
