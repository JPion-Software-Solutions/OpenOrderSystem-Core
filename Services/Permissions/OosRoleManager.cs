using System.Security.Claims;
using Microsoft.AspNetCore.Identity;

namespace OpenOrderSystem.Core.Services.Permissions;

/// <summary>
/// The app's <see cref="RoleManager{TRole}"/>. It refuses any change to the protected
/// <see cref="OosRoles.SystemAdmin"/> role (id <see cref="OosRoles.SystemAdminId"/>): it can't be deleted,
/// renamed or given claims. Other roles are unaffected.
/// </summary>
/// <remarks>
/// Registered in place of <c>RoleManager&lt;IdentityRole&gt;</c> by
/// <c>PermissionBuilderExtensions.AddOosPermissions</c>, so every caller gets it. Only writes made
/// straight to the database get past it. Membership is guarded by <see cref="OosUserManager"/>.
/// </remarks>
public class OosRoleManager(
    IRoleStore<IdentityRole> store,
    IEnumerable<IRoleValidator<IdentityRole>> roleValidators,
    ILookupNormalizer keyNormalizer,
    IdentityErrorDescriber errors,
    ILogger<RoleManager<IdentityRole>> logger)
    : RoleManager<IdentityRole>(store, roleValidators, keyNormalizer, errors, logger)
{
    /// <summary>The error code returned for a change to the protected role.</summary>
    public const string ProtectedRoleCode = "ProtectedRole";

    /// <summary>Deletes a role, unless it is <see cref="OosRoles.SystemAdmin"/>.</summary>
    public override Task<IdentityResult> DeleteAsync(IdentityRole role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return IsProtected(role) ? Task.FromResult(Protected("deleted")) : base.DeleteAsync(role);
    }

    /// <summary>Renames a role, unless it is <see cref="OosRoles.SystemAdmin"/>.</summary>
    public override Task<IdentityResult> SetRoleNameAsync(IdentityRole role, string? name)
    {
        ArgumentNullException.ThrowIfNull(role);
        return IsProtected(role) ? Task.FromResult(Protected("renamed")) : base.SetRoleNameAsync(role, name);
    }

    /// <summary>Adds a claim to a role, unless it is <see cref="OosRoles.SystemAdmin"/>.</summary>
    public override Task<IdentityResult> AddClaimAsync(IdentityRole role, Claim claim)
    {
        ArgumentNullException.ThrowIfNull(role);
        return IsProtected(role) ? Task.FromResult(Protected("given claims")) : base.AddClaimAsync(role, claim);
    }

    /// <summary>Removes a claim from a role, unless it is <see cref="OosRoles.SystemAdmin"/>.</summary>
    public override Task<IdentityResult> RemoveClaimAsync(IdentityRole role, Claim claim)
    {
        ArgumentNullException.ThrowIfNull(role);
        return IsProtected(role) ? Task.FromResult(Protected("changed")) : base.RemoveClaimAsync(role, claim);
    }

    /// <summary>
    /// Saves a role. A rename of <see cref="OosRoles.SystemAdmin"/> made by setting its properties and
    /// calling <c>UpdateAsync</c> is undone on the object and refused, so a later save of the same
    /// context can't write it either.
    /// </summary>
    protected override async Task<IdentityResult> UpdateRoleAsync(IdentityRole role)
    {
        if (IsProtected(role) && role.Name != OosRoles.SystemAdmin)
        {
            role.Name = OosRoles.SystemAdmin;
            role.NormalizedName = NormalizeKey(OosRoles.SystemAdmin);
            return Protected("renamed");
        }

        return await base.UpdateRoleAsync(role);
    }

    private static bool IsProtected(IdentityRole role) => role.Id == OosRoles.SystemAdminId;

    private static IdentityResult Protected(string what) => IdentityResult.Failed(new IdentityError
    {
        Code = ProtectedRoleCode,
        Description = $"The {OosRoles.SystemAdmin} role is built in and can't be {what}."
    });
}
