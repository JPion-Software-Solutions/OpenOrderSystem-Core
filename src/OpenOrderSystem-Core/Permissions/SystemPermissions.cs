using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Permissions;

/// <summary>Permissions for the dashboard's system pages: how the system itself runs.</summary>
public class SystemPermissions : IPermissionSet
{
    // Admin only: these pages hold the keys to other services and can take the whole system down.
    [Permission(
        "Manage System",
        "Lets the user change how email and text messages are sent, the passwords and keys stored in the keyring, " +
        "plugins and backups, and read the system logs.",
        DefaultRoles = [OosRoles.Admin])]
    public const string ManageSystem = "system.manage";
}
