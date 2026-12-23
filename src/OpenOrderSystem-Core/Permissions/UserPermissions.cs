using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Permissions;

/// <summary>
/// Permissions for accounts and roles. Each is limited by one rule, enforced by
/// <see cref="Services.Accounts.Interfaces.IUserAccountService"/>: a user can only act on an account whose permissions
/// are all their own too, and can only give a role or permission they hold. Only system admins can act on system
/// admins, or give the system admin role.
/// </summary>
public class UserPermissions : IPermissionSet
{
    [Permission(
        "Create User Accounts",
        "Lets the user add accounts. Without Grant Roles and Permissions, a new account gets only the default " +
        "roles, and only if the user holds every permission those roles have.",
        DefaultRoles = [OosRoles.Admin, OosRoles.Manager])]
    public const string CreateAccounts = "users.create";

    [Permission(
        "Reset Passwords",
        "Lets the user set a new password for an account without knowing the old one, for accounts that have no " +
        "permission the user lacks.",
        DefaultRoles = [OosRoles.Admin, OosRoles.Manager])]
    public const string ResetPasswords = "users.reset_password";

    // Admin only: disabling an account stops someone working.
    [Permission(
        "Manage User Accounts",
        "Lets the user change email addresses, and disable, enable and unlock accounts that have no permission the " +
        "user lacks.",
        DefaultRoles = [OosRoles.Admin])]
    public const string ManageAccounts = "users.manage";

    // Admin only: it decides who can do what.
    [Permission(
        "Grant Roles and Permissions",
        "Lets the user give accounts roles and individual permissions, and take them away. Only roles and " +
        "permissions the user holds can be given, and nobody can change their own.",
        DefaultRoles = [OosRoles.Admin])]
    public const string GrantAccess = "users.grant";

    [Permission(
        "Manage Roles",
        "Lets the user create and edit roles and choose the default roles for new accounts. A role can only be " +
        "given permissions the user holds. The system admin role can't be changed.")]
    public const string ManageRoles = "roles.manage";

    /// <summary>
    /// Every permission that opens the accounts page. Each shows only the actions it allows; see
    /// <see cref="Services.Permissions.Authorization.PermissionPolicies.AnyOf"/>.
    /// </summary>
    public static readonly string[] AccountsPage = [CreateAccounts, ResetPasswords, ManageAccounts, GrantAccess];
}
