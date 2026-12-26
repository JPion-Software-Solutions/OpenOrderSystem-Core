using System.ComponentModel.DataAnnotations;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

/// <summary>
/// A tag on a catalog item: tells the code that owns the tag to do something with the item, such as highlight it.
/// </summary>
/// <remarks>
/// <para>
/// Tags drive behavior; metadata describes the item. If removing it would change what the system does, it's a tag. If
/// the item would only be described less fully (calories, allergens, spice level), it's metadata.
/// </para>
/// <para>
/// A key has to be declared with <see cref="Services.Catalog.Tags.CatalogTagAttribute"/> before it can be put on an
/// item. A row whose key is no longer declared, say because its plugin was removed, is kept and ignored.
/// </para>
/// </remarks>
public abstract class CatalogTag
{
    public const int MaxKeyLength = 100;

    /// <summary>The tagged product, variant or option.</summary>
    public Guid ItemId { get; set; }

    [MaxLength(MaxKeyLength)]
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// The tag's value as JSON, or <see langword="null"/>. What it can hold depends on the tag's declared
    /// <see cref="Services.Catalog.Tags.CatalogTagValueType"/>.
    /// </summary>
    public string? ValueJson { get; set; }
}

/// <summary>A tag on a <see cref="Product"/>.</summary>
public class ProductTag : CatalogTag;

/// <summary>A tag on a <see cref="Variant"/>.</summary>
public class VariantTag : CatalogTag;

/// <summary>A tag on an <see cref="Option"/>.</summary>
public class OptionTag : CatalogTag;
