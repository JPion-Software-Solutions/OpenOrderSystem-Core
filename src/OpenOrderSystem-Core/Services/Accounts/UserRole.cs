using System.Text;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Accounts;

/// <summary>A role: a named set of permissions that accounts are put in.</summary>
/// <param name="Id">The Identity role id. It never changes, so references to a role (the default roles) survive a rename.</param>
/// <param name="Name">The stored name, such as <c>shift_lead</c> (see <see cref="RoleNames"/>).</param>
/// <param name="Grants">The permissions it gives, as stored: permission keys, or area wildcards such as <c>devices.*</c>. Sorted.</param>
/// <param name="MemberCount">How many accounts are in it.</param>
/// <param name="IsSystemAdmin">Whether it's the protected system admin role, which has every permission and can't be changed.</param>
public sealed record UserRole(string Id, string Name, IReadOnlyList<string> Grants, int MemberCount, bool IsSystemAdmin);

/// <summary>A new role.</summary>
/// <param name="Name">Its name as typed, such as "Shift lead". Stored as <see cref="RoleNames.Normalize"/> gives it.</param>
/// <param name="Grants">The permissions it gives.</param>
public sealed record NewUserRole(string Name, IReadOnlyList<string> Grants);

/// <summary>Changes to a role. A <c>null</c> part is left as it is.</summary>
/// <param name="Name">The new name, as typed.</param>
/// <param name="Grants">The permissions it gives after the change.</param>
public sealed record UserRoleChanges(string? Name = null, IReadOnlyList<string>? Grants = null);

/// <summary>What one user may do on the roles page.</summary>
/// <param name="CanManage">Whether they can add, change and delete roles (<see cref="Core.Permissions.UserPermissions.ManageRoles"/>).</param>
/// <param name="IsSystemAdmin">Whether they're a system admin, who can also give area wildcards.</param>
/// <param name="GrantablePermissions">The permissions they can put in a role: the ones they hold.</param>
/// <param name="ReachableRoles">
/// The ids of the roles they can change or delete: those whose permissions they all hold. Never the system admin
/// role.
/// </param>
public sealed record RoleAccess(
    bool CanManage,
    bool IsSystemAdmin,
    IReadOnlyList<PermissionDescriptor> GrantablePermissions,
    IReadOnlySet<string> ReachableRoles);

/// <summary>
/// How role names are stored: lowercase words joined by underscores, like the built-in <c>system_admin</c>, so
/// "Shift lead" is stored as <c>shift_lead</c> and shown as "Shift lead" again.
/// </summary>
public static class RoleNames
{
    /// <summary>The longest stored name.</summary>
    public const int MaxLength = 64;

    /// <summary>
    /// The stored form of a typed name, or <c>null</c> if it can't be one: letters, digits, spaces, hyphens and
    /// underscores only, starting with a letter, at most <see cref="MaxLength"/> characters.
    /// </summary>
    public static string? Normalize(string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed)) return null;

        var name = new StringBuilder();
        var gap = false;
        foreach (var c in typed.Trim())
        {
            if (c is ' ' or '-' or '_')
            {
                gap = true;
                continue;
            }
            if (!char.IsAsciiLetterOrDigit(c)) return null;
            if (gap && name.Length > 0) name.Append('_');
            gap = false;
            name.Append(char.ToLowerInvariant(c));
        }

        return name.Length is > 0 and <= MaxLength && char.IsAsciiLetter(name[0]) ? name.ToString() : null;
    }

    /// <summary>A stored name for people: <c>system_admin</c> reads "System admin".</summary>
    public static string Display(string name)
    {
        var text = name.Replace('_', ' ').Trim();
        return text.Length == 0 ? name : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
