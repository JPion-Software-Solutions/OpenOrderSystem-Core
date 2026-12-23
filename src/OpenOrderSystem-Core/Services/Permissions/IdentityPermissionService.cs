using System.Collections.Frozen;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;
using OpenOrderSystem.Core.Data.DataModels.V2.Auth;

namespace OpenOrderSystem.Core.Services.Permissions;

/// <summary>
/// The <see cref="IPermissionService"/> backed by ASP.NET Identity: grants are role and user claims of type
/// <see cref="PermissionGrants.ClaimType"/>, and role membership is Identity's. Members of
/// <see cref="OosRoles.SystemAdmin"/> (recognized by its fixed id) hold every permission.
/// </summary>
/// <remarks>
/// Checks read through <see cref="IMemoryCache"/>: one entry holds every role's grants, and one entry per
/// user holds that user's role ids and direct grants. Both expire after <see cref="CacheLifetime"/>, and this
/// service removes the affected entry whenever it changes a grant or a membership, so its own edits apply
/// at once and edits made around it apply within <see cref="CacheLifetime"/>.
/// </remarks>
public sealed class IdentityPermissionService(
    OosDbContext db,
    UserManager<OosUser> userManager,
    RoleManager<IdentityRole> roleManager,
    IPermissionCatalog catalog,
    IMemoryCache cache,
    IOptions<IdentityOptions> identityOptions) : IPermissionService
{
    /// <summary>How long cached grants and memberships are kept before being read again.</summary>
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(1);

    private const string RoleGrantsCacheKey = "oos:permissions:roles";
    private static string UserCacheKey(string userId) => $"oos:permissions:user:{userId}";

    /// <summary>A user's role ids and direct grants, as cached.</summary>
    private sealed record UserSources(string[] RoleIds, string[] DirectGrants);

    // ---------------------------------------------------------------- checks

    /// <inheritdoc />
    public Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permission)
    {
        RequireDeclared(permission);
        return UserIdOf(user) is { } userId ? HasDeclaredPermissionAsync(userId, permission) : Task.FromResult(false);
    }

    /// <inheritdoc />
    public Task<bool> HasPermissionAsync(string userId, string permission)
    {
        ArgumentNullException.ThrowIfNull(userId);
        RequireDeclared(permission);
        return HasDeclaredPermissionAsync(userId, permission);
    }

    /// <inheritdoc />
    public Task<IReadOnlySet<string>> GetPermissionsAsync(ClaimsPrincipal user) =>
        UserIdOf(user) is { } userId
            ? GetPermissionsAsync(userId)
            : Task.FromResult<IReadOnlySet<string>>(FrozenSet<string>.Empty);

    /// <inheritdoc />
    public Task<bool> IsSystemAdminAsync(ClaimsPrincipal user) =>
        UserIdOf(user) is { } userId ? IsSystemAdminAsync(userId) : Task.FromResult(false);

    /// <inheritdoc />
    public async Task<bool> IsSystemAdminAsync(string userId)
    {
        ArgumentNullException.ThrowIfNull(userId);
        return IsSystemAdmin(await GetUserSourcesAsync(userId));
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>> GetPermissionsAsync(string userId)
    {
        ArgumentNullException.ThrowIfNull(userId);
        if (IsSystemAdmin(await GetUserSourcesAsync(userId)))
            return catalog.Permissions.Select(p => p.Key).ToFrozenSet(StringComparer.Ordinal);

        var grants = await GetEffectiveGrantsAsync(userId);

        return catalog.Permissions
            .Select(p => p.Key)
            .Where(key => grants.Any(g => PermissionGrants.Matches(g, key)))
            .ToFrozenSet(StringComparer.Ordinal);
    }

    private async Task<bool> HasDeclaredPermissionAsync(string userId, string permission)
    {
        if (IsSystemAdmin(await GetUserSourcesAsync(userId))) return true;
        var grants = await GetEffectiveGrantsAsync(userId);
        return grants.Any(g => PermissionGrants.Matches(g, permission));
    }

    /// <summary>
    /// The user id of a principal signed in with the Identity cookie, or null for any other principal.
    /// Other identities on the same principal (a device credential, say) are ignored.
    /// </summary>
    private string? UserIdOf(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var identity = user.Identities.FirstOrDefault(i =>
            i.IsAuthenticated && i.AuthenticationType == IdentityConstants.ApplicationScheme);

        var userId = identity?.FindFirst(identityOptions.Value.ClaimsIdentity.UserIdClaimType)?.Value;
        return string.IsNullOrEmpty(userId) ? null : userId;
    }

    private void RequireDeclared(string permission)
    {
        ArgumentNullException.ThrowIfNull(permission);
        if (!catalog.TryGet(permission, out _))
            throw new ArgumentException(
                $"\"{permission}\" is not a declared permission. Declare it as a [Permission] const on an IPermissionSet class.",
                nameof(permission));
    }

    /// <summary>Every grant the user holds, directly or through roles, wildcards unexpanded.</summary>
    private async Task<IEnumerable<string>> GetEffectiveGrantsAsync(string userId)
    {
        var sources = await GetUserSourcesAsync(userId);
        if (sources.RoleIds.Length == 0) return sources.DirectGrants;

        var roleGrants = await GetRoleGrantMapAsync();
        return sources.DirectGrants.Concat(sources.RoleIds.SelectMany(id =>
            roleGrants.TryGetValue(id, out var grants) ? grants : []));
    }

    private static bool IsSystemAdmin(UserSources sources) =>
        sources.RoleIds.Contains(OosRoles.SystemAdminId, StringComparer.Ordinal);

    private async Task<UserSources> GetUserSourcesAsync(string userId)
    {
        if (cache.TryGetValue(UserCacheKey(userId), out UserSources? cached) && cached is not null)
            return cached;

        var roleIds = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == userId)
            .Select(ur => ur.RoleId)
            .ToArrayAsync();
        var direct = await db.UserClaims.AsNoTracking()
            .Where(c => c.UserId == userId && c.ClaimType == PermissionGrants.ClaimType && c.ClaimValue != null)
            .Select(c => c.ClaimValue!)
            .ToArrayAsync();

        var sources = new UserSources(roleIds, direct);
        cache.Set(UserCacheKey(userId), sources, CacheLifetime);
        return sources;
    }

    private async Task<FrozenDictionary<string, string[]>> GetRoleGrantMapAsync()
    {
        if (cache.TryGetValue(RoleGrantsCacheKey, out FrozenDictionary<string, string[]>? cached) && cached is not null)
            return cached;

        var rows = await db.RoleClaims.AsNoTracking()
            .Where(c => c.ClaimType == PermissionGrants.ClaimType && c.ClaimValue != null)
            .Select(c => new { c.RoleId, Grant = c.ClaimValue! })
            .ToListAsync();

        var map = rows
            .GroupBy(r => r.RoleId, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(r => r.Grant).Distinct(StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);

        cache.Set(RoleGrantsCacheKey, map, CacheLifetime);
        return map;
    }

    // ---------------------------------------------------------------- reads

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>?> GetRoleGrantsAsync(string roleName)
    {
        ArgumentNullException.ThrowIfNull(roleName);
        if (await roleManager.FindByNameAsync(roleName) is not { } role) return null;
        return GrantsIn(await roleManager.GetClaimsAsync(role));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>?> GetUserGrantsAsync(string userId)
    {
        ArgumentNullException.ThrowIfNull(userId);
        if (await userManager.FindByIdAsync(userId) is not { } user) return null;
        return GrantsIn(await userManager.GetClaimsAsync(user));
    }

    private static string[] GrantsIn(IEnumerable<Claim> claims) => claims
        .Where(c => c.Type == PermissionGrants.ClaimType)
        .Select(c => c.Value)
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToArray();

    // ---------------------------------------------------------------- edits

    /// <inheritdoc />
    public async Task<IdentityResult> GrantToRoleAsync(string roleName, string grant)
    {
        ArgumentNullException.ThrowIfNull(roleName);
        RequireGrantable(grant);
        if (await roleManager.FindByNameAsync(roleName) is not { } role) return RoleNotFound(roleName);
        if (role.Id == OosRoles.SystemAdminId) return SystemAdminGrants();

        var claims = await roleManager.GetClaimsAsync(role);
        if (claims.Any(c => c.Type == PermissionGrants.ClaimType && c.Value == grant)) return IdentityResult.Success;

        var result = await roleManager.AddClaimAsync(role, new Claim(PermissionGrants.ClaimType, grant));
        cache.Remove(RoleGrantsCacheKey);
        return result;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> RevokeFromRoleAsync(string roleName, string grant)
    {
        ArgumentNullException.ThrowIfNull(roleName);
        ArgumentNullException.ThrowIfNull(grant);
        if (await roleManager.FindByNameAsync(roleName) is not { } role) return RoleNotFound(roleName);
        if (role.Id == OosRoles.SystemAdminId) return SystemAdminGrants();

        var claims = await roleManager.GetClaimsAsync(role);
        if (!claims.Any(c => c.Type == PermissionGrants.ClaimType && c.Value == grant)) return IdentityResult.Success;

        var result = await roleManager.RemoveClaimAsync(role, new Claim(PermissionGrants.ClaimType, grant));
        cache.Remove(RoleGrantsCacheKey);
        return result;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> GrantToUserAsync(string userId, string grant)
    {
        ArgumentNullException.ThrowIfNull(userId);
        RequireGrantable(grant);
        if (await userManager.FindByIdAsync(userId) is not { } user) return UserNotFound(userId);

        var claims = await userManager.GetClaimsAsync(user);
        if (claims.Any(c => c.Type == PermissionGrants.ClaimType && c.Value == grant)) return IdentityResult.Success;

        var result = await userManager.AddClaimAsync(user, new Claim(PermissionGrants.ClaimType, grant));
        cache.Remove(UserCacheKey(userId));
        return result;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> RevokeFromUserAsync(string userId, string grant)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(grant);
        if (await userManager.FindByIdAsync(userId) is not { } user) return UserNotFound(userId);

        var claims = await userManager.GetClaimsAsync(user);
        if (!claims.Any(c => c.Type == PermissionGrants.ClaimType && c.Value == grant)) return IdentityResult.Success;

        var result = await userManager.RemoveClaimAsync(user, new Claim(PermissionGrants.ClaimType, grant));
        cache.Remove(UserCacheKey(userId));
        return result;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> AddUserToRoleAsync(string userId, string roleName)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(roleName);
        if (await userManager.FindByIdAsync(userId) is not { } user) return UserNotFound(userId);
        if (!await roleManager.RoleExistsAsync(roleName)) return RoleNotFound(roleName);
        if (await userManager.IsInRoleAsync(user, roleName)) return IdentityResult.Success;

        var result = await userManager.AddToRoleAsync(user, roleName);
        cache.Remove(UserCacheKey(userId));
        return result.Succeeded ? await userManager.UpdateSecurityStampAsync(user) : result;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> RemoveUserFromRoleAsync(string userId, string roleName)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(roleName);
        if (await userManager.FindByIdAsync(userId) is not { } user) return UserNotFound(userId);
        if (!await roleManager.RoleExistsAsync(roleName)) return RoleNotFound(roleName);
        if (!await userManager.IsInRoleAsync(user, roleName)) return IdentityResult.Success;

        var result = await userManager.RemoveFromRoleAsync(user, roleName);
        cache.Remove(UserCacheKey(userId));
        return result.Succeeded ? await userManager.UpdateSecurityStampAsync(user) : result;
    }

    /// <summary>A grant must be well formed, and a plain key must be declared; wildcards may match nothing yet.</summary>
    private void RequireGrantable(string grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        if (!PermissionGrants.IsValidGrant(grant))
            throw new ArgumentException(
                $"\"{grant}\" is not a valid grant. Use a permission key or an area wildcard such as \"devices.*\".",
                nameof(grant));
        if (!PermissionGrants.IsWildcard(grant) && !catalog.TryGet(grant, out _))
            throw new ArgumentException($"\"{grant}\" is not a declared permission.", nameof(grant));
    }

    private static IdentityResult SystemAdminGrants() => IdentityResult.Failed(new IdentityError
    {
        Code = OosRoleManager.ProtectedRoleCode,
        Description = $"The {OosRoles.SystemAdmin} role holds every permission and its grants can't be changed."
    });

    private static IdentityResult RoleNotFound(string roleName) => IdentityResult.Failed(new IdentityError
    {
        Code = "RoleNotFound",
        Description = $"There is no role named \"{roleName}\"."
    });

    private static IdentityResult UserNotFound(string userId) => IdentityResult.Failed(new IdentityError
    {
        Code = "UserNotFound",
        Description = $"There is no user with id \"{userId}\"."
    });
}
