namespace OpenOrderSystem.Core.Services.Permissions;

/// <summary>
/// The roles the system creates. <see cref="SystemAdmin"/> is protected; the others are ordinary roles.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="SystemAdmin"/> exists on every install and can't be renamed, deleted or given claims. Its
/// members hold every permission. There is always at least one member: <see cref="OosUserManager"/>
/// refuses to remove the last one or to delete their account. It's recreated at startup if it's missing
/// (see <c>EnsureCoreUserRolesCreated</c>).
/// </para>
/// <para>
/// <see cref="Admin"/>, <see cref="Manager"/> and <see cref="Staff"/> are created once, the first time an
/// install starts, and are then ordinary roles: admins can edit, rename or delete them, and they get their
/// permissions through grants and <see cref="PermissionAttribute.DefaultRoles"/> like any other role.
/// </para>
/// </remarks>
public static class OosRoles
{
    /// <summary>The protected role whose members hold every permission.</summary>
    public const string SystemAdmin = "system_admin";

    /// <summary>
    /// The fixed Identity id of the <see cref="SystemAdmin"/> role, the same on every install. A GUID like
    /// every other role id. Checks use the id, so the role is recognized even if its name were changed in
    /// the database. Never change it: existing installs would no longer recognize their system admins.
    /// </summary>
    public const string SystemAdminId = "3ec9e38a-3537-43eb-a591-e482a96ea9c0";

    /// <summary>An ordinary role created at first start for administrators.</summary>
    public const string Admin = "admin";

    /// <summary>An ordinary role created at first start for store managers.</summary>
    public const string Manager = "manager";

    /// <summary>An ordinary role created at first start for staff.</summary>
    public const string Staff = "staff";

    /// <summary>The ordinary roles created once, the first time an install starts.</summary>
    public static IReadOnlyList<string> InitialRoles { get; } = [Admin, Manager, Staff];

    /// <summary>Whether <paramref name="roleName"/> names <see cref="SystemAdmin"/>, ignoring case.</summary>
    public static bool IsSystemAdmin(string? roleName) =>
        string.Equals(roleName?.Trim(), SystemAdmin, StringComparison.OrdinalIgnoreCase);
}
