namespace OpenOrderSystem.Core.Services.Config;

/// <summary>
/// Configuration store keys for site-wide settings that no single service owns, such as the store's branding.
/// Keys owned by a service live with that service (for example <see cref="Ordering.OrderingConfigKeys"/>).
/// </summary>
public static class SiteConfigKeys
{
    /// <summary>
    /// The store's display name, shown on auth pages, window titles and the ping endpoint. No default; callers
    /// decide what to show when it is unset. Set in the settings by combining <see cref="SiteConfigKeys.BusinessName"/>
    /// and <see cref="SiteConfigKeys.LocationName"/> as a single string $"{BusinessName} {Location Name}"
    /// </summary>
    public const string StoreNameFull = "site:store_name_full";
    
    /// <summary>
    /// Name of the business
    /// </summary>
    public const string BusinessName = "site:business_name";
    
    /// <summary>
    /// Name of the location
    /// </summary>
    public const string LocationName = "site:location_name";

    /// <summary>
    /// The business's physical address: a JSON-encoded <see cref="Addresses.PostalAddress"/>, normalized and validated
    /// against its country's format when saved.
    /// </summary>
    public const string BusinessAddress = "site:business_address";

    /// <summary>The phone number customers can reach the business at, as it should be shown to them.</summary>
    public const string BusinessPhone = "site:business_phone";

    /// <summary>
    /// URL of the store's logo image. No default; pages hide the logo when it is unset or fails to load.
    /// </summary>
    public const string LogoUrl = "site:logo_url";

    /// <summary>
    /// What the site root (<c>/</c>) shows. Customers and clients are given only the bare address, so it decides
    /// where they land:
    /// <list type="bullet">
    ///   <item><see cref="UseInternalCustomerUi"/>: OOS's own simplified customer ordering UI.</item>
    ///   <item><see cref="UseExternalCustomerUiPrefix"/> followed by a URL: that external ordering provider.</item>
    ///   <item>Unset, or anything else: the staff terminal, behind the login.</item>
    /// </list>
    /// </summary>
    public const string CustomerUi = "site:customer_ui";

    /// <summary>The <see cref="CustomerUi"/> value that serves OOS's own customer ordering UI at the site root.</summary>
    public const string UseInternalCustomerUi = "__INTERNAL_UI_ENABLED__";

    /// <summary>
    /// Starts a <see cref="CustomerUi"/> value that sends the site root to an external ordering provider: the rest of
    /// the value is its URL.
    /// </summary>
    public const string UseExternalCustomerUiPrefix = "__REDIRECT_TO:";
}
