using Microsoft.AspNetCore.Identity;

namespace OpenOrderSystem.Core.Services.Accounts.Interfaces;

/// <summary>
/// Scoped service for the accounts people sign in with: listing, adding, changing, disabling, resetting passwords,
/// giving roles and individual permissions, and the default roles for new accounts. Service accounts
/// (<c>UserFlags.ServiceAccount</c>, one per API key) are invisible to it: they're never listed, and every change to
/// one fails with <see cref="AccountErrors.NotFound"/>.
/// </summary>
/// <remarks>
/// <para>
/// Each change names the acting user (<c>actorId</c>), and the service checks everything itself, whoever calls it:
/// </para>
/// <list type="bullet">
/// <item>the permission the change needs (<see cref="Core.Permissions.UserPermissions"/>);</item>
/// <item><b>reach</b>: a user can only act on an account with no permission they lack, and only a system admin can
/// act on a system admin's account;</item>
/// <item>a user can only give a role whose permissions they all hold, and only permissions they hold; only a system
/// admin gives the system admin role or wildcard grants;</item>
/// <item>without <see cref="Core.Permissions.UserPermissions.GrantAccess"/>, a new account gets the default roles,
/// and only if the user is within reach of them (they set its password, so they could sign in as it);</item>
/// <item>nobody changes their own roles or permissions, or disables their own account; the last system admin stays
/// one (<see cref="Permissions.OosUserManager"/>).</item>
/// </list>
/// <para>
/// Disabling locks the account out with no end date, so every sign-in path refuses it, and ends its sessions at
/// their next security stamp check. Changing an email address, roles or a password also ends the account's other
/// sessions; a caller changing its own account should refresh its sign-in afterwards. Permission changes apply at
/// once.
/// </para>
/// </remarks>
public interface IUserAccountService
{
    /// <summary>Every account, by user name.</summary>
    Task<IReadOnlyList<UserAccount>> ListAsync();

    /// <summary>One account, or <c>null</c> if there's none with that id or it's a service account.</summary>
    Task<UserAccount?> GetAsync(string id);

    /// <summary>
    /// One page of accounts: those on the chosen tab (active, which includes accounts locked for a while; disabled;
    /// or all), sorted, with how many there are on each tab. A page past the end gives the last page.
    /// </summary>
    Task<AccountList> QueryAsync(AccountQuery query);

    /// <summary>
    /// What the actor may do: which actions, which roles and permissions they can give, and which of
    /// <paramref name="accounts"/> they can reach. Reach costs a permission lookup per account, so pass only the
    /// accounts being shown.
    /// </summary>
    Task<AccountAccess> GetAccessAsync(string actorId, IEnumerable<UserAccount> accounts);

    /// <summary>Adds an account with a starting password, in the chosen roles or the default ones.</summary>
    /// <returns>
    /// Failed with Identity's errors (user name taken or not allowed, password too weak, email not valid) or this
    /// service's (<see cref="AccountErrors"/>). Nothing is saved when it fails.
    /// </returns>
    Task<IdentityResult> CreateAsync(string actorId, NewUserAccount account);

    /// <summary>
    /// Changes an account's email address (needs Manage User Accounts) and its roles and direct grants (needs Grant
    /// Roles and Permissions). All or nothing.
    /// </summary>
    Task<IdentityResult> UpdateAsync(string actorId, string id, UserAccountChanges changes);

    /// <summary>Sets a new password, without the old one.</summary>
    Task<IdentityResult> ResetPasswordAsync(string actorId, string id, string newPassword);

    /// <summary>Stops an account from signing in until it's enabled again, and ends its sessions.</summary>
    Task<IdentityResult> DisableAsync(string actorId, string id);

    /// <summary>Lets a disabled or locked account sign in again.</summary>
    Task<IdentityResult> EnableAsync(string actorId, string id);

    /// <summary>The roles a new account gets when none are chosen, by name.</summary>
    Task<IReadOnlyList<string>> GetDefaultRolesAsync();

    /// <summary>
    /// Sets the default roles (needs Manage Roles). Each role added must be within the actor's reach (one already a
    /// default can stay), and the system admin role can't be one.
    /// </summary>
    Task<IdentityResult> SetDefaultRolesAsync(string actorId, IReadOnlyList<string> roleNames);
}
