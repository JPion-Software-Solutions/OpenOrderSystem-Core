using Microsoft.AspNetCore.Identity;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Accounts;

/// <summary>Whether an account can sign in.</summary>
public enum AccountStatus
{
    /// <summary>The account can sign in.</summary>
    Active,

    /// <summary>Locked for a while after too many wrong passwords. It unlocks by itself at <see cref="UserAccount.LockedUntil"/>.</summary>
    Locked,

    /// <summary>Disabled by an admin. It stays that way until an admin enables it.</summary>
    Disabled,
}

/// <summary>An account a person signs in with. Service accounts are never returned as one.</summary>
/// <param name="Id">The Identity user id.</param>
/// <param name="UserName">The name the person signs in with. It can't be changed.</param>
/// <param name="Email">The email address, or <c>null</c> when there is none.</param>
/// <param name="Roles">The names of the account's roles, sorted.</param>
/// <param name="DirectGrants">
/// Permissions given to the account itself rather than through a role, sorted. Usually permission keys; a system
/// admin may also give area wildcards such as <c>devices.*</c>.
/// </param>
/// <param name="Status">Whether it can sign in.</param>
/// <param name="LockedUntil">When a <see cref="AccountStatus.Locked"/> account unlocks; otherwise <c>null</c>.</param>
/// <param name="TwoFactorEnabled">Whether the account signs in with a second step.</param>
/// <param name="IsSystemAdmin">Whether the account is in <see cref="Permissions.OosRoles.SystemAdmin"/>.</param>
public sealed record UserAccount(
    string Id,
    string UserName,
    string? Email,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> DirectGrants,
    AccountStatus Status,
    DateTimeOffset? LockedUntil,
    bool TwoFactorEnabled,
    bool IsSystemAdmin);

/// <summary>A new account.</summary>
/// <param name="UserName">The name to sign in with.</param>
/// <param name="Email">An email address, or <c>null</c>.</param>
/// <param name="Password">The starting password.</param>
/// <param name="Roles">
/// The roles to put it in, or <c>null</c> for the default roles. Choosing roles needs
/// <see cref="Core.Permissions.UserPermissions.GrantAccess"/>.
/// </param>
public sealed record NewUserAccount(string UserName, string? Email, string Password, IReadOnlyList<string>? Roles = null);

/// <summary>Changes to an account. A <c>null</c> part is left as it is.</summary>
/// <param name="Email">The new email address; empty removes it.</param>
/// <param name="Roles">The account's roles after the change.</param>
/// <param name="Grants">The account's direct grants (permissions given to it, not through a role) after the change.</param>
public sealed record UserAccountChanges(
    string? Email = null,
    IReadOnlyList<string>? Roles = null,
    IReadOnlyList<string>? Grants = null);

/// <summary>Which accounts a list shows.</summary>
public enum AccountFilter
{
    /// <summary>Accounts that can sign in, and those locked for a while after wrong passwords.</summary>
    Active,

    /// <summary>Accounts an admin disabled.</summary>
    Disabled,

    /// <summary>Every account.</summary>
    All,
}

/// <summary>The order a list of accounts is in.</summary>
public enum AccountSort
{
    /// <summary>By user name, A to Z.</summary>
    Name,

    /// <summary>By user name, Z to A.</summary>
    NameDescending,

    /// <summary>By email address, A to Z; accounts without one last.</summary>
    Email,
}

/// <summary>One page of a list of accounts.</summary>
/// <param name="Filter">Which accounts.</param>
/// <param name="Sort">In what order.</param>
/// <param name="Page">Which page, from 1.</param>
/// <param name="PageSize">How many accounts a page holds.</param>
public sealed record AccountQuery(
    AccountFilter Filter = AccountFilter.Active,
    AccountSort Sort = AccountSort.Name,
    int Page = 1,
    int PageSize = AccountQuery.DefaultPageSize)
{
    /// <summary>The page size the accounts page uses.</summary>
    public const int DefaultPageSize = 25;
}

/// <summary>A page of accounts, with what's needed to draw the tabs and the pager.</summary>
/// <param name="Items">The accounts on the page.</param>
/// <param name="Page">The page shown, from 1. A page past the end gives the last.</param>
/// <param name="PageCount">How many pages there are; at least 1.</param>
/// <param name="MatchCount">How many accounts are on the chosen tab.</param>
/// <param name="ActiveCount">How many accounts are on the Active tab.</param>
/// <param name="DisabledCount">How many accounts are on the Disabled tab.</param>
public sealed record AccountList(
    IReadOnlyList<UserAccount> Items,
    int Page,
    int PageCount,
    int MatchCount,
    int ActiveCount,
    int DisabledCount)
{
    /// <summary>How many accounts there are on the All tab.</summary>
    public int AllCount => ActiveCount + DisabledCount;
}

/// <summary>What one user may do on the accounts page.</summary>
/// <param name="IsSystemAdmin">Whether the user is a system admin.</param>
/// <param name="CanCreate">Whether they can add accounts at all (<see cref="Core.Permissions.UserPermissions.CreateAccounts"/>).</param>
/// <param name="CanResetPasswords">Whether they can reset passwords (<see cref="Core.Permissions.UserPermissions.ResetPasswords"/>).</param>
/// <param name="CanManage">
/// Whether they can change email addresses and disable, enable and unlock accounts
/// (<see cref="Core.Permissions.UserPermissions.ManageAccounts"/>).
/// </param>
/// <param name="CanGrant">Whether they can give roles and permissions (<see cref="Core.Permissions.UserPermissions.GrantAccess"/>).</param>
/// <param name="CanManageRoles">Whether they can edit roles and the default roles (<see cref="Core.Permissions.UserPermissions.ManageRoles"/>).</param>
/// <param name="DefaultRoles">The roles a new account gets when none are chosen, by name.</param>
/// <param name="DefaultRolesWithinReach">
/// Whether the user holds every permission the default roles have. Without <paramref name="CanGrant"/>, they can
/// only add accounts when this is true.
/// </param>
/// <param name="AssignableRoles">The roles they can give, by name. Empty without <paramref name="CanGrant"/>.</param>
/// <param name="GrantablePermissions">The permissions they can give. Empty without <paramref name="CanGrant"/>.</param>
/// <param name="ReachableAccounts">
/// The ids of the accounts asked about that they can act on: those with no permission the user lacks (and, for a
/// system admin's account, only when the user is one too).
/// </param>
public sealed record AccountAccess(
    bool IsSystemAdmin,
    bool CanCreate,
    bool CanResetPasswords,
    bool CanManage,
    bool CanGrant,
    bool CanManageRoles,
    IReadOnlyList<string> DefaultRoles,
    bool DefaultRolesWithinReach,
    IReadOnlyList<string> AssignableRoles,
    IReadOnlyList<PermissionDescriptor> GrantablePermissions,
    IReadOnlySet<string> ReachableAccounts)
{
    /// <summary>Whether the user can add accounts right now.</summary>
    public bool CanCreateNow => CanCreate && (CanGrant || DefaultRolesWithinReach);
}

/// <summary>
/// The error codes <see cref="Interfaces.IUserAccountService"/> returns besides Identity's own, in
/// <see cref="IdentityResult.Errors"/>.
/// </summary>
public static class AccountErrors
{
    /// <summary>There is no such account, or it's a service account.</summary>
    public const string NotFound = "AccountNotFound";

    /// <summary>The user lacks the permission this change needs.</summary>
    public const string NotAllowed = "AccountChangeNotAllowed";

    /// <summary>The account has a permission the user lacks, so the user can't change it.</summary>
    public const string OutOfReach = "AccountOutOfReach";

    /// <summary>The account is a system admin's, and only a system admin can change it.</summary>
    public const string SystemAdminOnly = "SystemAdminOnly";

    /// <summary>Only a system admin can put an account in, or take it out of, the system admin role.</summary>
    public const string SystemAdminRole = "SystemAdminRole";

    /// <summary>The role has a permission the user lacks, so the user can't give it.</summary>
    public const string RoleOutOfReach = "RoleOutOfReach";

    /// <summary>The user can't give this permission: they don't hold it, or it's a wildcard and they aren't a system admin.</summary>
    public const string GrantOutOfReach = "GrantOutOfReach";

    /// <summary>The default roles have a permission the user lacks, so the user can't add accounts with them.</summary>
    public const string DefaultRolesOutOfReach = "DefaultRolesOutOfReach";

    /// <summary>People can't change their own roles or permissions.</summary>
    public const string OwnAccess = "OwnAccess";

    /// <summary>People can't disable their own account.</summary>
    public const string OwnAccount = "OwnAccount";

    /// <summary>A role that doesn't exist was asked for.</summary>
    public const string UnknownRole = "UnknownRole";

    /// <summary>A permission that isn't declared, or a grant that isn't well formed, was asked for.</summary>
    public const string UnknownPermission = "UnknownPermission";

    /// <summary>There is no such role.</summary>
    public const string RoleNotFound = "RoleNotFound";

    /// <summary>A role name that can't be stored (see <see cref="RoleNames.Normalize"/>).</summary>
    public const string InvalidRoleName = "InvalidRoleName";

    /// <summary>The system admin role can't be a default role.</summary>
    public const string SystemAdminDefault = "SystemAdminDefault";

    internal static IdentityResult Fail(string code, string description) =>
        IdentityResult.Failed(new IdentityError { Code = code, Description = description });
}
