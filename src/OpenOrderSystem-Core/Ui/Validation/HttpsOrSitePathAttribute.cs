// OpenOrderSystem.Core/Ui/Validation/HttpsOrSitePathAttribute.cs

using System.ComponentModel.DataAnnotations;

namespace OpenOrderSystem.Core.Ui.Validation;

/// <summary>
/// A link or image source that is safe to put in a page: an absolute <c>https://</c> URL, or a path on this site
/// (<c>/media/logo.png</c>). Rejects other schemes (<c>javascript:</c>, <c>data:</c>, <c>http:</c>, which would cause
/// mixed-content warnings) and paths a browser reads as another host (<c>//host</c>, <c>/\host</c>). Empty values
/// pass; add <c>[Required]</c> when one is needed.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class HttpsOrSitePathAttribute() : ValidationAttribute("{0} must be an https:// URL or a path on this site.")
{
    /// <inheritdoc />
    public override bool IsValid(object? value) => value is not string text || string.IsNullOrEmpty(text) || IsSafe(text);

    /// <summary>Whether <paramref name="value"/> is an https URL or a site path.</summary>
    public static bool IsSafe(string value)
    {
        if (value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return false;

        if (value.StartsWith('/'))
            return value.Length == 1 || (value[1] != '/' && value[1] != '\\');

        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
               && uri.Scheme == Uri.UriSchemeHttps
               && !string.IsNullOrEmpty(uri.Host)
               && string.IsNullOrEmpty(uri.UserInfo);
    }
}
