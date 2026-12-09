using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace OpenOrderSystem.Core.Services.Permissions;

/// <summary>
/// The app's <see cref="UserManager{TUser}"/>. It refuses to leave the install without a system admin:
/// the last member of <see cref="OosRoles.SystemAdmin"/> can't be removed from the role or deleted.
/// </summary>
/// <remarks>
/// <para>
/// This is the one place the service layer refuses an admin's action: with no system admin left, nobody
/// could manage the system from inside it. Everything else, including locking out or changing the
/// password of the last system admin, is allowed; recovery mode can fix those.
/// </para>
/// <para>
/// Registered in place of <c>UserManager&lt;IdentityUser&gt;</c> by
/// <c>PermissionBuilderExtensions.AddOosPermissions</c>, so every caller gets it, legacy code included.
/// Only writes made straight to the database get past it.
/// </para>
/// </remarks>
public class OosUserManager(
    IUserStore<IdentityUser> store,
    IOptions<IdentityOptions> optionsAccessor,
    IPasswordHasher<IdentityUser> passwordHasher,
    IEnumerable<IUserValidator<IdentityUser>> userValidators,
    IEnumerable<IPasswordValidator<IdentityUser>> passwordValidators,
    ILookupNormalizer keyNormalizer,
    IdentityErrorDescriber errors,
    IServiceProvider services,
    ILogger<UserManager<IdentityUser>> logger)
    : UserManager<IdentityUser>(store, optionsAccessor, passwordHasher, userValidators, passwordValidators,
        keyNormalizer, errors, services, logger)
{
    /// <summary>The error code returned when a change would leave no system admin.</summary>
    public const string LastSystemAdminCode = "LastSystemAdmin";

    /// <summary>Deletes a user, unless they are the last system admin.</summary>
    public override async Task<IdentityResult> DeleteAsync(IdentityUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (await IsLastSystemAdminAsync(user))
            return LastSystemAdmin($"\"{user.UserName}\" is the last system admin and can't be deleted. Make someone else a system admin first.");
        return await base.DeleteAsync(user);
    }

    /// <summary>Removes a user from a role, unless it would leave <see cref="OosRoles.SystemAdmin"/> empty.</summary>
    public override async Task<IdentityResult> RemoveFromRoleAsync(IdentityUser user, string role)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (OosRoles.IsSystemAdmin(role) && await IsLastSystemAdminAsync(user))
            return LastSystemAdminRemoval(user);
        return await base.RemoveFromRoleAsync(user, role);
    }

    /// <summary>Removes a user from roles, unless it would leave <see cref="OosRoles.SystemAdmin"/> empty.</summary>
    public override async Task<IdentityResult> RemoveFromRolesAsync(IdentityUser user, IEnumerable<string> roles)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(roles);
        var list = roles.ToList();
        if (list.Any(OosRoles.IsSystemAdmin) && await IsLastSystemAdminAsync(user))
            return LastSystemAdminRemoval(user);
        return await base.RemoveFromRolesAsync(user, list);
    }

    /// <summary>Whether <paramref name="user"/> is a system admin and no one else is.</summary>
    private async Task<bool> IsLastSystemAdminAsync(IdentityUser user)
    {
        if (!SupportsUserRole || !await IsInRoleAsync(user, OosRoles.SystemAdmin)) return false;
        var members = await GetUsersInRoleAsync(OosRoles.SystemAdmin);
        return members.All(m => m.Id == user.Id);
    }

    private static IdentityResult LastSystemAdminRemoval(IdentityUser user) =>
        LastSystemAdmin($"\"{user.UserName}\" is the last system admin and can't be removed from {OosRoles.SystemAdmin}. Make someone else a system admin first.");

    private static IdentityResult LastSystemAdmin(string description) =>
        IdentityResult.Failed(new IdentityError { Code = LastSystemAdminCode, Description = description });
}
