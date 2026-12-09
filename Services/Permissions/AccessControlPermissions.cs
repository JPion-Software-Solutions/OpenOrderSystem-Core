using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Permissions;

/// <summary>Permissions for managing who can do what.</summary>
public sealed class AccessControlPermissions : IPermissionSet
{
    /// <summary>
    /// Manage roles, role membership and permission grants. Whoever holds this can give themselves any
    /// other permission, so treat it as full control.
    /// </summary>
    [Permission("Manage permissions",
        "Create and edit roles, add and remove users from roles, and grant or revoke permissions. Holders can give themselves any permission.",
        DefaultRoles = ["admin"])]
    public const string Manage = "permissions.manage";
}
