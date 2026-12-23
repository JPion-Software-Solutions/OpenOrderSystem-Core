using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Accounts.Interfaces;
using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Accounts;

/// <summary>
/// The <see cref="IRoleService"/> backed by ASP.NET Identity. Reads query <see cref="OosDbContext"/>; roles are
/// added, renamed and deleted through <see cref="RoleManager{TRole}"/> (<see cref="OosRoleManager"/>), and their
/// permissions changed through <see cref="IPermissionService"/>, which keeps its permission cache in step.
/// </summary>
public sealed class RoleService(
    OosDbContext db,
    RoleManager<IdentityRole> roleManager,
    IPermissionService permissions,
    IPermissionCatalog catalog,
    ILogger<RoleService> logger) : IRoleService
{
    // ---------------------------------------------------------------- reads

    /// <inheritdoc />
    public async Task<IReadOnlyList<UserRole>> ListAsync()
    {
        var roles = await db.Roles.AsNoTracking()
            .Where(r => r.Name != null)
            .Select(r => new { r.Id, r.Name })
            .ToListAsync();

        var grants = (await db.RoleClaims.AsNoTracking()
                .Where(c => c.ClaimType == PermissionGrants.ClaimType && c.ClaimValue != null)
                .Select(c => new { c.RoleId, Grant = c.ClaimValue! })
                .ToListAsync())
            .GroupBy(c => c.RoleId)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Grant).Distinct().Order(StringComparer.Ordinal).ToList());

        var members = await db.UserRoles.AsNoTracking()
            .GroupBy(ur => ur.RoleId)
            .Select(g => new { RoleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.RoleId, g => g.Count);

        return roles
            .Select(r => new UserRole(r.Id, r.Name!, grants.GetValueOrDefault(r.Id) ?? [], members.GetValueOrDefault(r.Id),
                r.Id == OosRoles.SystemAdminId))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<RoleAccess> GetAccessAsync(string actorId)
    {
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        var canManage = actor.Holds(UserPermissions.ManageRoles);

        var reachable = new HashSet<string>(StringComparer.Ordinal);
        if (canManage)
            foreach (var role in await ListAsync())
                if (!role.IsSystemAdmin && actor.Covers(role.Grants, catalog)) reachable.Add(role.Id);

        return new RoleAccess(
            CanManage: canManage,
            IsSystemAdmin: actor.IsSystemAdmin,
            GrantablePermissions: canManage
                ? catalog.Permissions.Where(p => actor.Holds(p.Key))
                    .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase).ToList()
                : [],
            ReachableRoles: reachable);
    }

    // ---------------------------------------------------------------- writes

    /// <inheritdoc />
    public async Task<IdentityResult> CreateAsync(string actorId, NewUserRole role)
    {
        ArgumentNullException.ThrowIfNull(role);
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        if (!actor.Holds(UserPermissions.ManageRoles)) return ActorAccess.NotAllowed("add roles");

        if (RoleNames.Normalize(role.Name) is not { } name) return InvalidName();
        var grants = role.Grants.Distinct(StringComparer.Ordinal).ToList();
        foreach (var grant in grants)
            if (actor.RefuseGrant(grant, catalog) is { } refused) return refused;

        // RoleManager saves as it goes; the transaction makes the role and its permissions one change.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await roleManager.CreateAsync(new IdentityRole(name));
        if (!result.Succeeded) return result;

        foreach (var grant in grants)
            if (await permissions.GrantToRoleAsync(name, grant) is { Succeeded: false } failed) return failed;

        await transaction.CommitAsync();
        logger.LogInformation("Role {Role} created by {ActorId} with permissions {Grants}.", name, actor.Id, Names(grants));
        return IdentityResult.Success;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> UpdateAsync(string actorId, string id, UserRoleChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        if (!actor.Holds(UserPermissions.ManageRoles)) return ActorAccess.NotAllowed("change roles");
        var (role, current, refused) = await LoadInReachAsync(actor, id);
        if (refused is not null) return refused;

        // ---- what changes
        var name = role!.Name!;
        if (changes.Name is not null)
        {
            if (RoleNames.Normalize(changes.Name) is not { } wanted) return InvalidName();
            name = wanted;
        }
        var renamed = name != role.Name;

        var add = new List<string>();
        var remove = new List<string>();
        if (changes.Grants is { } wantedGrants)
        {
            add = wantedGrants.Distinct(StringComparer.Ordinal).Except(current!, StringComparer.Ordinal).ToList();
            remove = current!.Except(wantedGrants, StringComparer.Ordinal).ToList();
        }

        // ---- may they
        foreach (var grant in add)
            if (actor.RefuseGrant(grant, catalog) is { } grantRefused) return grantRefused;

        if (!renamed && add.Count + remove.Count == 0) return IdentityResult.Success;

        // ---- change, all or nothing
        await using var transaction = await db.Database.BeginTransactionAsync();

        var oldName = role.Name!;
        if (renamed)
        {
            var result = await roleManager.SetRoleNameAsync(role, name);
            if (result.Succeeded) result = await roleManager.UpdateAsync(role);
            if (!result.Succeeded) return result;
        }

        foreach (var grant in add)
            if (await permissions.GrantToRoleAsync(name, grant) is { Succeeded: false } failed) return failed;
        foreach (var grant in remove)
            if (await permissions.RevokeFromRoleAsync(name, grant) is { Succeeded: false } failed) return failed;

        await transaction.CommitAsync();
        logger.LogInformation(
            "Role {Role} ({RoleId}) changed by {ActorId}: name {OldName} -> {NewName}, permissions +{Added} -{Removed}.",
            name, id, actor.Id, oldName, name, Names(add), Names(remove));
        return IdentityResult.Success;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> DeleteAsync(string actorId, string id)
    {
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        if (!actor.Holds(UserPermissions.ManageRoles)) return ActorAccess.NotAllowed("delete roles");
        var (role, current, refused) = await LoadInReachAsync(actor, id);
        if (refused is not null) return refused;

        await using var transaction = await db.Database.BeginTransactionAsync();

        // Revoking first clears the cached role grants, so members lose the permissions now rather than when
        // their cached memberships expire.
        foreach (var grant in current!)
            if (await permissions.RevokeFromRoleAsync(role!.Name!, grant) is { Succeeded: false } failed) return failed;

        var result = await roleManager.DeleteAsync(role!);
        if (!result.Succeeded) return result;

        await transaction.CommitAsync();
        logger.LogInformation("Role {Role} ({RoleId}) deleted by {ActorId}.", role!.Name, id, actor.Id);
        return IdentityResult.Success;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>
    /// The tracked role and its current grants, or why the actor can't change it: it doesn't exist, is the system
    /// admin role, or has a permission the actor lacks.
    /// </summary>
    private async Task<(IdentityRole? Role, IReadOnlyList<string>? Grants, IdentityResult? Refused)> LoadInReachAsync(
        ActorAccess actor, string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (await roleManager.FindByIdAsync(id) is not { Name: not null } role)
            return (null, null, AccountErrors.Fail(AccountErrors.RoleNotFound, "That role doesn't exist."));

        if (role.Id == OosRoles.SystemAdminId)
            return (null, null, AccountErrors.Fail(OosRoleManager.ProtectedRoleCode,
                "The system admin role has every permission and can't be changed or deleted."));

        var grants = await permissions.GetRoleGrantsAsync(role.Name) ?? [];
        return actor.Covers(grants, catalog)
            ? (role, grants, null)
            : (null, null, AccountErrors.Fail(AccountErrors.RoleOutOfReach,
                $"The {RoleNames.Display(role.Name)} role has permissions you don't, so you can't change it."));
    }

    private static IdentityResult InvalidName() =>
        AccountErrors.Fail(AccountErrors.InvalidRoleName,
            $"Give the role a name of up to {RoleNames.MaxLength} letters, numbers and spaces, starting with a letter.");

    private static string Names(IEnumerable<string> names) =>
        string.Join(", ", names) is { Length: > 0 } text ? text : "none";
}
