using OpenOrderSystem.Core.Services.Addresses;
using OpenOrderSystem.Core.Services.Ordering;
using OpenOrderSystem.Core.Ui.Oos;

namespace OpenOrderSystem.Core.ConfigKeys;

/// <summary>
/// Configuration store keys for site-wide settings that no single service owns, such as the store's branding.
/// Keys owned by a service live with that service (for example <see cref="OrderingConfigKeys"/>).
/// </summary>
public static class Site
{
    /// <summary>
    /// The store's display name, shown on auth pages, window titles and the ping endpoint. No default; callers
    /// decide what to show when it is unset. Set in the settings by combining <see cref="Site.BusinessName"/>
    /// and <see cref="Site.LocationName"/> as a single string $"{BusinessName} {Location Name}"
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
    /// The business's physical address: a JSON-encoded <see cref="PostalAddress"/>, normalized and validated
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
    ///   <item><see cref="OosController.UseInternalCustomerUi"/>: OOS's own simplified customer ordering UI.</item>
    ///   <item><see cref="OosController.UseExternalCustomerUiPrefix"/> followed by a URL: that external ordering provider.</item>
    ///   <item><see cref="OosController.UseStaffDashboard"/> OOS's staff dashboard behind a login.</item>
    ///   <item>Unset, or anything else: the staff terminal, behind the login.</item>
    /// </list>
    /// </summary>
    public const string HomeTargetRoute = "site:home_target_route";
}
