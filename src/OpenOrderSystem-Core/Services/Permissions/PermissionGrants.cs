using System.Text.RegularExpressions;

namespace OpenOrderSystem.Core.Services.Permissions;

/// <summary>
/// The rules for permission keys and grants: the claim type grants are stored under, what a well-formed
/// key or grant looks like, and how a grant matches a key.
/// </summary>
/// <remarks>
/// A grant is one of:
/// <list type="bullet">
/// <item>a permission key, such as <c>devices.enroll</c>, which matches only that key;</item>
/// <item>an area wildcard, such as <c>devices.*</c>, which matches every key starting with <c>devices.</c>,
/// including ones declared later.</item>
/// </list>
/// There is no grant for every permission: members of <see cref="OosRoles.SystemAdmin"/> hold them all.
/// </remarks>
public static partial class PermissionGrants
{
    /// <summary>
    /// The Identity claim type grants are stored under, as role claims (granted to everyone in the role)
    /// and user claims (granted directly to one user).
    /// </summary>
    public const string ClaimType = "oos:permission";

    /// <summary>
    /// Whether <paramref name="key"/> is a well-formed permission key: two or more dot-separated segments
    /// of lowercase letters, digits and underscores, each starting with a letter.
    /// </summary>
    public static bool IsValidKey(string? key) => key is not null && KeyPattern().IsMatch(key);

    /// <summary>
    /// Whether <paramref name="grant"/> is well formed: one or more key segments followed by <c>.*</c>, or
    /// a well-formed key. Says nothing about whether a matching permission is declared.
    /// </summary>
    public static bool IsValidGrant(string? grant) =>
        grant is not null && (IsValidKey(grant) || AreaPattern().IsMatch(grant));

    /// <summary>Whether <paramref name="grant"/> is an area wildcard.</summary>
    public static bool IsWildcard(string grant) => grant.EndsWith(".*", StringComparison.Ordinal);

    /// <summary>
    /// Whether <paramref name="grant"/> gives <paramref name="key"/>. Case-sensitive; keys and grants are
    /// lowercase by definition.
    /// </summary>
    public static bool Matches(string grant, string key)
    {
        if (grant.EndsWith(".*", StringComparison.Ordinal))
            return key.StartsWith(grant.AsSpan(0, grant.Length - 1), StringComparison.Ordinal);
        return string.Equals(grant, key, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)*\.\*$", RegexOptions.CultureInvariant)]
    private static partial Regex AreaPattern();
}
