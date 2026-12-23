using System.Security.Claims;
using Microsoft.AspNetCore.Identity;

namespace OpenOrderSystem.Core.Services.Permissions.Interfaces;

/// <summary>
/// Checks and edits permission grants. Grants are Identity claims of type
/// <see cref="PermissionGrants.ClaimType"/>: role claims for everyone in a role, user claims for one user.
/// See <see cref="PermissionGrants"/> for what a grant can be. Members of the protected
/// <see cref="OosRoles.SystemAdmin"/> role hold every permission without any grant.
/// </summary>
/// <remarks>
/// <para>
/// Checks look grants up live (through a short cache this service clears whenever it makes a change), so
/// edits made through this service apply on the user's next request without signing in again. Edits made
/// around it, straight through <c>UserManager</c> or <c>RoleManager</c>, apply within a minute or so.
/// </para>
/// <para>
/// Nothing here refuses an edit for being risky (freedom to be stupid): revoking every
/// <c>users.grant</c> grant, or granting <c>devices.*</c> to everyone, is allowed. The admin UI and
/// <see cref="Accounts.Interfaces.IUserAccountService"/> add the friction. The one exception is the system
/// admin role, which keeps the system manageable: it can't be given or lose grants, and its last member can't be removed (see <see cref="OosUserManager"/>
/// and <see cref="OosRoleManager"/>).
/// </para>
/// </remarks>
public interface IPermissionService
{
    /// <summary>
    /// Whether the signed-in user has <paramref name="permission"/>. Only a user signed in with the
    /// Identity cookie (<see cref="IdentityConstants.ApplicationScheme"/>) can have permissions; any other
    /// principal, such as a device credential or an anonymous visitor, has none.
    /// </summary>
    /// <param name="user">The principal, usually <c>HttpContext.User</c>.</param>
    /// <param name="permission">A declared permission key.</param>
    /// <exception cref="ArgumentException">Thrown if <paramref name="permission"/> is not declared.</exception>
    Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permission);

    /// <summary>
    /// Whether the user with this Identity id has <paramref name="permission"/>, through a role or a direct
    /// grant. For checks without a session, such as approving a device enrollment with a password.
    /// </summary>
    /// <param name="userId">The Identity user id. An unknown id has no permissions.</param>
    /// <param name="permission">A declared permission key.</param>
    /// <exception cref="ArgumentException">Thrown if <paramref name="permission"/> is not declared.</exception>
    Task<bool> HasPermissionAsync(string userId, string permission);

    /// <summary>
    /// Whether the signed-in user is a member of <see cref="OosRoles.SystemAdmin"/>. False for any principal
    /// not signed in with the Identity cookie. Looked up live, like permissions.
    /// </summary>
    Task<bool> IsSystemAdminAsync(ClaimsPrincipal user);

    /// <summary>Whether the user with this Identity id is a member of <see cref="OosRoles.SystemAdmin"/>.</summary>
    /// <param name="userId">The Identity user id. An unknown id is not a system admin.</param>
    Task<bool> IsSystemAdminAsync(string userId);

    /// <summary>
    /// Every declared permission the signed-in user has, for deciding what to show. Empty for any principal
    /// not signed in with the Identity cookie; every declared key for a system admin.
    /// </summary>
    Task<IReadOnlySet<string>> GetPermissionsAsync(ClaimsPrincipal user);

    /// <summary>Every declared permission the user with this Identity id has.</summary>
    Task<IReadOnlySet<string>> GetPermissionsAsync(string userId);

    /// <summary>The grants held by a role, as stored (wildcards are not expanded), ordered.</summary>
    /// <param name="roleName">The role name, matched the way Identity matches it.</param>
    /// <returns>The grants, or <see langword="null"/> if there is no such role.</returns>
    Task<IReadOnlyList<string>?> GetRoleGrantsAsync(string roleName);

    /// <summary>The grants given directly to a user, as stored (not through roles), ordered.</summary>
    /// <returns>The grants, or <see langword="null"/> if there is no such user.</returns>
    Task<IReadOnlyList<string>?> GetUserGrantsAsync(string userId);

    /// <summary>
    /// Gives a role a grant. Does nothing and succeeds if the role already has it.
    /// </summary>
    /// <param name="roleName">The role name, matched the way Identity matches it.</param>
    /// <param name="grant">A declared permission key, or an area wildcard such as <c>devices.*</c>.</param>
    /// <returns>
    /// Failed if there is no such role, the role is <see cref="OosRoles.SystemAdmin"/>
    /// (<see cref="OosRoleManager.ProtectedRoleCode"/>), or Identity refused the change.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// Thrown if <paramref name="grant"/> is malformed, or is a plain key that isn't declared.
    /// </exception>
    Task<IdentityResult> GrantToRoleAsync(string roleName, string grant);

    /// <summary>
    /// Takes a grant away from a role. Does nothing and succeeds if the role doesn't have it. Any stored
    /// value can be revoked, including keys no longer declared.
    /// </summary>
    /// <returns>
    /// Failed if there is no such role, the role is <see cref="OosRoles.SystemAdmin"/>
    /// (<see cref="OosRoleManager.ProtectedRoleCode"/>), or Identity refused the change.
    /// </returns>
    Task<IdentityResult> RevokeFromRoleAsync(string roleName, string grant);

    /// <summary>
    /// Gives one user a grant directly. Does nothing and succeeds if the user already has it directly.
    /// </summary>
    /// <param name="userId">The Identity user id.</param>
    /// <param name="grant">A declared permission key, or an area wildcard such as <c>devices.*</c>.</param>
    /// <returns>Failed if there is no such user or Identity refused the change.</returns>
    /// <exception cref="ArgumentException">
    /// Thrown if <paramref name="grant"/> is malformed, or is a plain key that isn't declared.
    /// </exception>
    Task<IdentityResult> GrantToUserAsync(string userId, string grant);

    /// <summary>
    /// Takes a direct grant away from a user. Grants the user has through a role are not affected. Does
    /// nothing and succeeds if the user doesn't have it directly.
    /// </summary>
    /// <returns>Failed if there is no such user or Identity refused the change.</returns>
    Task<IdentityResult> RevokeFromUserAsync(string userId, string grant);

    /// <summary>
    /// Adds a user to a role through <c>UserManager</c>, then updates the user's security stamp (Identity
    /// doesn't on its own), which ends the user's other sessions at their next stamp check. Succeeds
    /// without change if the user is already in it.
    /// </summary>
    /// <returns>Failed if there is no such user or role, or Identity refused the change.</returns>
    Task<IdentityResult> AddUserToRoleAsync(string userId, string roleName);

    /// <summary>
    /// Removes a user from a role through <c>UserManager</c>, then updates the user's security stamp
    /// (Identity doesn't on its own), which ends the user's other sessions at their next stamp check.
    /// Succeeds without change if the user isn't in it.
    /// </summary>
    /// <returns>
    /// Failed if there is no such user or role, the user is the last system admin
    /// (<see cref="OosUserManager.LastSystemAdminCode"/>), or Identity refused the change.
    /// </returns>
    Task<IdentityResult> RemoveUserFromRoleAsync(string userId, string roleName);
}
