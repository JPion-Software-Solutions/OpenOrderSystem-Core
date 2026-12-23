using Microsoft.AspNetCore.Identity;

namespace OpenOrderSystem.Core.Services.Accounts.Interfaces;

/// <summary>
/// Scoped service for roles: listing them, adding them, renaming them, choosing their permissions and deleting
/// them. Who is in a role is changed on accounts (<see cref="IUserAccountService"/>), and so are the default roles.
/// </summary>
/// <remarks>
/// <para>Every change needs <see cref="Core.Permissions.UserPermissions.ManageRoles"/>, and the service checks the
/// same reach rules as for accounts, whoever calls it:</para>
/// <list type="bullet">
/// <item>a user can only change or delete a role whose permissions they all hold;</item>
/// <item>they can only put permissions they hold into a role; only a system admin puts in area wildcards
/// (<c>devices.*</c>); a wildcard already in a role can stay;</item>
/// <item>the system admin role can't be changed or deleted (<see cref="Permissions.OosRoleManager"/>).</item>
/// </list>
/// <para>
/// Changes apply to every member at once. Deleting a role takes its permissions away from its members first, so
/// nobody keeps them while caches catch up. Renaming keeps the role's id, so its members and its place among the
/// default roles stay. (Legacy pages that check roles by name don't follow a rename.)
/// </para>
/// </remarks>
public interface IRoleService
{
    /// <summary>Every role, by name.</summary>
    Task<IReadOnlyList<UserRole>> ListAsync();

    /// <summary>What the actor may do: whether they can manage roles, what they can put in one, and which roles they can change.</summary>
    Task<RoleAccess> GetAccessAsync(string actorId);

    /// <summary>Adds a role with its permissions.</summary>
    /// <returns>
    /// Failed with Identity's errors (the name is taken) or this service's (<see cref="AccountErrors"/>). Nothing is
    /// saved when it fails.
    /// </returns>
    Task<IdentityResult> CreateAsync(string actorId, NewUserRole role);

    /// <summary>Renames a role and changes its permissions. All or nothing.</summary>
    Task<IdentityResult> UpdateAsync(string actorId, string id, UserRoleChanges changes);

    /// <summary>Deletes a role. Its members lose its permissions; their accounts stay.</summary>
    Task<IdentityResult> DeleteAsync(string actorId, string id);
}
