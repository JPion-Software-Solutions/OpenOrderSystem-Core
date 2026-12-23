using Microsoft.AspNetCore.Identity;
using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Accounts;

/// <summary>
/// The person making a change, read once per call, and the reach rules the account and role services share: you
/// can't give, or act on, more than you have yourself.
/// </summary>
/// <param name="Id">Their user id.</param>
/// <param name="IsSystemAdmin">Whether they're a system admin.</param>
/// <param name="Permissions">Every declared permission they hold, wildcards expanded.</param>
internal sealed record ActorAccess(string Id, bool IsSystemAdmin, IReadOnlySet<string> Permissions)
{
    public static async Task<ActorAccess> LoadAsync(IPermissionService permissions, string actorId)
    {
        ArgumentNullException.ThrowIfNull(actorId);
        return new ActorAccess(actorId, await permissions.IsSystemAdminAsync(actorId),
            await permissions.GetPermissionsAsync(actorId));
    }

    public bool Holds(string permission) => Permissions.Contains(permission);

    /// <summary>Whether they hold every declared permission these grants give (a role's, say).</summary>
    public bool Covers(IEnumerable<string> grants, IPermissionCatalog catalog)
    {
        var list = grants as IReadOnlyCollection<string> ?? grants.ToList();
        return catalog.Permissions
            .Select(p => p.Key)
            .Where(key => list.Any(grant => PermissionGrants.Matches(grant, key)))
            .All(Holds);
    }

    /// <summary>
    /// Why they can't give a grant, or <c>null</c> if they can: it isn't a declared permission or a well-formed
    /// wildcard, they don't hold it, or it's a wildcard and they aren't a system admin. A wildcard also covers
    /// permissions added later, which nobody else is known to hold.
    /// </summary>
    public IdentityResult? RefuseGrant(string grant, IPermissionCatalog catalog)
    {
        if (!PermissionGrants.IsValidGrant(grant) ||
            (!PermissionGrants.IsWildcard(grant) && !catalog.TryGet(grant, out _)))
            return AccountErrors.Fail(AccountErrors.UnknownPermission, $"There's no permission \"{grant}\".");

        if (PermissionGrants.IsWildcard(grant))
            return IsSystemAdmin
                ? null
                : AccountErrors.Fail(AccountErrors.GrantOutOfReach, "Only a system admin can give a whole area of permissions.");

        return Holds(grant)
            ? null
            : AccountErrors.Fail(AccountErrors.GrantOutOfReach,
                $"You don't have the {(catalog.TryGet(grant, out var d) ? d.DisplayName : grant)} permission, so you can't give it.");
    }

    /// <summary>The refusal for lacking the permission a change needs.</summary>
    public static IdentityResult NotAllowed(string what) =>
        AccountErrors.Fail(AccountErrors.NotAllowed, $"You don't have permission to {what}.");
}
