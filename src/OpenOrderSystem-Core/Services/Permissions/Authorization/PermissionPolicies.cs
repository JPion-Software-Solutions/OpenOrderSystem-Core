namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Policy names built from permissions, for <c>[Authorize(Policy = ...)]</c> and <c>NavNode.Policy</c>. A single
/// permission's policy name is its key; these cover the rest.
/// </summary>
public static class PermissionPolicies
{
    private const string AnyOfPrefix = "any:";

    /// <summary>
    /// The name of a policy met by holding any one of <paramref name="permissions"/>, such as a page whose actions
    /// each need a different permission. The same set gives the same name in any order.
    /// <see cref="RequiresAnyPermissionAttribute"/> uses it.
    /// </summary>
    /// <exception cref="ArgumentException">No permissions were given.</exception>
    public static string AnyOf(params string[] permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (permissions.Length == 0) throw new ArgumentException("Name at least one permission.", nameof(permissions));
        return AnyOfPrefix + string.Join('|', permissions.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    /// <summary>The permissions in an <see cref="AnyOf"/> policy name, or <c>null</c> for any other name.</summary>
    internal static string[]? ParseAnyOf(string policyName) =>
        policyName.StartsWith(AnyOfPrefix, StringComparison.Ordinal)
            ? policyName[AnyOfPrefix.Length..].Split('|', StringSplitOptions.RemoveEmptyEntries)
            : null;
}
