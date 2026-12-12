namespace OpenOrderSystem.Core.Services.Config;

/// <summary>
/// Configuration store keys for site-wide settings that no single service owns, such as the store's branding.
/// Keys owned by a service live with that service (for example <see cref="Ordering.OrderingConfigKeys"/>).
/// </summary>
public static class SiteConfigKeys
{
    /// <summary>
    /// The store's display name, shown on auth pages, window titles and the ping endpoint. No default; callers
    /// decide what to show when it is unset.
    /// </summary>
    public const string StoreName = "site:store_name";

    /// <summary>
    /// URL of the store's logo image. No default; pages hide the logo when it is unset or fails to load.
    /// </summary>
    public const string LogoUrl = "site:logo_url";
}
