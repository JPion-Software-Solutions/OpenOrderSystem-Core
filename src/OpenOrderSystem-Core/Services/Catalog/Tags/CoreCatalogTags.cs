namespace OpenOrderSystem.Core.Services.Catalog.Tags;

/// <summary>The catalog tags core declares.</summary>
public sealed class CoreCatalogTags : ICatalogTagSet
{
    [CatalogTag("Highlighted", "Makes the menu stand this item out, such as a staff pick or something new.")]
    public const string Highlighted = "core.highlighted";

    [CatalogTag("On special", "Makes the menu show that this item has a promotion running.")]
    public const string OnSpecial = "core.on_special";

    [CatalogTag("Promoted offer", "Offers the listed items along with this one, such as a drink with a burger.",
        ValueType = CatalogTagValueType.Items, ValueRequired = true)]
    public const string PromotedOffer = "core.promoted_offer";
}
