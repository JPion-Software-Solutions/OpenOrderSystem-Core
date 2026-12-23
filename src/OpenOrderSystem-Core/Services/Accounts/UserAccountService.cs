using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Auth;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Accounts.Interfaces;
using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Accounts;

/// <summary>
/// The <see cref="IUserAccountService"/> backed by ASP.NET Identity. Reads query <see cref="OosDbContext"/>; writes
/// go through <see cref="UserManager{TUser}"/> (<see cref="OosUserManager"/>), and roles and grants through
/// <see cref="IPermissionService"/>, which keeps its permission cache in step.
/// </summary>
public sealed class UserAccountService(
    OosDbContext db,
    UserManager<OosUser> userManager,
    RoleManager<IdentityRole> roleManager,
    IPermissionService permissions,
    IPermissionCatalog catalog,
    IDefaultRolesStore defaultRoles,
    ILogger<UserAccountService> logger) : IUserAccountService
{
    /// <summary>
    /// The lockout end that marks an account disabled rather than locked after failed sign-ins: far enough ahead
    /// that it never passes, and within every provider's date range.
    /// </summary>
    public static readonly DateTimeOffset DisabledUntil = new(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);

    private sealed record RoleInfo(string Id, string Name);

    // ---------------------------------------------------------------- reads

    /// <inheritdoc />
    public async Task<IReadOnlyList<UserAccount>> ListAsync()
    {
        var users = await People().ToListAsync();
        var roles = await RolesByUserAsync(null);
        var grants = await GrantsByUserAsync(null);
        return users
            .Select(u => ToAccount(u, roles.GetValueOrDefault(u.Id), grants.GetValueOrDefault(u.Id)))
            .OrderBy(a => a.UserName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<UserAccount?> GetAsync(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        var user = await People().FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return null;
        var roles = await RolesByUserAsync([id]);
        var grants = await GrantsByUserAsync([id]);
        return ToAccount(user, roles.GetValueOrDefault(id), grants.GetValueOrDefault(id));
    }

    /// <inheritdoc />
    public async Task<AccountList> QueryAsync(AccountQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var pageSize = Math.Max(1, query.PageSize);

        // Status comes from the lockout end, which not every provider can compare in SQL (SQLite can't compare
        // DateTimeOffset), so the tab, sort and page are worked out here. Only the page's roles and grants are read.
        var now = DateTimeOffset.UtcNow;
        var people = (await People().ToListAsync())
            .Select(u => (User: u, Status: StatusOf(u, now).Status))
            .ToList();

        var disabledCount = people.Count(p => p.Status == AccountStatus.Disabled);
        var shown = query.Filter switch
        {
            AccountFilter.Active => people.Where(p => p.Status != AccountStatus.Disabled),
            AccountFilter.Disabled => people.Where(p => p.Status == AccountStatus.Disabled),
            _ => people,
        };

        var byName = StringComparer.OrdinalIgnoreCase;
        var sorted = query.Sort switch
        {
            AccountSort.NameDescending => shown.OrderByDescending(p => p.User.UserName, byName),
            // Accounts with no email go last, by name.
            AccountSort.Email => shown.OrderBy(p => p.User.Email is null).ThenBy(p => p.User.Email, byName)
                .ThenBy(p => p.User.UserName, byName),
            _ => shown.OrderBy(p => p.User.UserName, byName),
        };
        var matching = sorted.Select(p => p.User).ToList();

        var pageCount = Math.Max(1, (matching.Count + pageSize - 1) / pageSize);
        var page = Math.Clamp(query.Page, 1, pageCount);
        var users = matching.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        var ids = users.Select(u => u.Id).ToList();
        var roles = await RolesByUserAsync(ids);
        var grants = await GrantsByUserAsync(ids);
        return new AccountList(
            Items: users.Select(u => ToAccount(u, roles.GetValueOrDefault(u.Id), grants.GetValueOrDefault(u.Id))).ToList(),
            Page: page,
            PageCount: pageCount,
            MatchCount: matching.Count,
            ActiveCount: people.Count - disabledCount,
            DisabledCount: disabledCount);
    }

    /// <inheritdoc />
    public async Task<AccountAccess> GetAccessAsync(string actorId, IEnumerable<UserAccount> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        var canGrant = actor.Holds(UserPermissions.GrantAccess);

        var defaults = await DefaultRolesAsync();
        var defaultsInReach = true;
        foreach (var role in defaults)
            defaultsInReach &= await RoleInReachAsync(actor, role) is null;

        var assignable = new List<string>();
        if (canGrant)
            foreach (var role in await AllRolesAsync())
                if (await RoleInReachAsync(actor, role) is null) assignable.Add(role.Name);

        var reachable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var account in accounts)
            if (await AccountInReachAsync(actor, account) is null) reachable.Add(account.Id);

        return new AccountAccess(
            IsSystemAdmin: actor.IsSystemAdmin,
            CanCreate: actor.Holds(UserPermissions.CreateAccounts),
            CanResetPasswords: actor.Holds(UserPermissions.ResetPasswords),
            CanManage: actor.Holds(UserPermissions.ManageAccounts),
            CanGrant: canGrant,
            CanManageRoles: actor.Holds(UserPermissions.ManageRoles),
            DefaultRoles: defaults.Select(r => r.Name).ToList(),
            DefaultRolesWithinReach: defaultsInReach,
            AssignableRoles: assignable.Order(StringComparer.OrdinalIgnoreCase).ToList(),
            GrantablePermissions: canGrant
                ? catalog.Permissions.Where(p => actor.Holds(p.Key))
                    .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase).ToList()
                : [],
            ReachableAccounts: reachable);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetDefaultRolesAsync() =>
        (await DefaultRolesAsync()).Select(r => r.Name).ToList();

    // ---------------------------------------------------------------- writes

    /// <inheritdoc />
    public async Task<IdentityResult> CreateAsync(string actorId, NewUserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        if (!actor.Holds(UserPermissions.CreateAccounts))
            return ActorAccess.NotAllowed("add accounts");

        var email = NullIfBlank(account.Email);
        if (CheckEmail(email) is { } badEmail) return badEmail;

        List<RoleInfo> roles;
        if (account.Roles is null)
        {
            roles = await DefaultRolesAsync();
            foreach (var role in roles)
                if (await RoleInReachAsync(actor, role) is not null)
                    return AccountErrors.Fail(AccountErrors.DefaultRolesOutOfReach,
                        $"New accounts get the {role.Name} role, which has permissions you don't. Ask an admin to " +
                        "add this account.");
        }
        else
        {
            if (!actor.Holds(UserPermissions.GrantAccess))
                return ActorAccess.NotAllowed("choose an account's roles");
            var found = await FindRolesAsync(account.Roles);
            if (found.Refused is not null) return found.Refused;
            roles = found.Roles;
            foreach (var role in roles)
                if (await RoleInReachAsync(actor, role) is { } refused) return refused;
        }

        var user = new OosUser { UserName = account.UserName.Trim(), Email = email };

        // UserManager saves as it goes; the transaction makes the account and its roles one change.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await userManager.CreateAsync(user, account.Password);
        if (!result.Succeeded) return result;

        foreach (var role in roles)
        {
            result = await permissions.AddUserToRoleAsync(user.Id, role.Name);
            if (!result.Succeeded) return result;
        }

        await transaction.CommitAsync();
        logger.LogInformation("Account {UserName} ({UserId}) created by {ActorId}, roles: {Roles}.",
            user.UserName, user.Id, actor.Id, Names(roles.Select(r => r.Name)));
        return IdentityResult.Success;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> UpdateAsync(string actorId, string id, UserAccountChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        var (user, account, refused) = await LoadInReachAsync(actor, id);
        if (refused is not null) return refused;

        // ---- what changes
        var email = changes.Email is null ? account!.Email : NullIfBlank(changes.Email);
        var emailChanges = !string.Equals(email, account!.Email, StringComparison.OrdinalIgnoreCase);

        var addRoles = new List<RoleInfo>();
        var removeRoles = new List<string>();
        if (changes.Roles is { } wantedRoles)
        {
            var found = await FindRolesAsync(wantedRoles.Except(account.Roles, StringComparer.Ordinal).ToList());
            if (found.Refused is not null) return found.Refused;
            addRoles = found.Roles;
            removeRoles = account.Roles.Except(wantedRoles, StringComparer.Ordinal).ToList();
        }

        var addGrants = new List<string>();
        var removeGrants = new List<string>();
        if (changes.Grants is { } wantedGrants)
        {
            addGrants = wantedGrants.Distinct(StringComparer.Ordinal).Except(account.DirectGrants, StringComparer.Ordinal).ToList();
            removeGrants = account.DirectGrants.Except(wantedGrants, StringComparer.Ordinal).ToList();
        }

        var accessChanges = addRoles.Count + removeRoles.Count + addGrants.Count + removeGrants.Count > 0;

        // ---- may they
        if (emailChanges)
        {
            if (!actor.Holds(UserPermissions.ManageAccounts)) return ActorAccess.NotAllowed("change email addresses");
            if (CheckEmail(email) is { } badEmail) return badEmail;
        }

        if (accessChanges)
        {
            if (!actor.Holds(UserPermissions.GrantAccess)) return ActorAccess.NotAllowed("change roles and permissions");
            if (actor.Id == id)
                return AccountErrors.Fail(AccountErrors.OwnAccess,
                    "You can't change your own roles or permissions. Ask another admin.");
            foreach (var role in addRoles)
                if (await RoleInReachAsync(actor, role) is { } roleRefused) return roleRefused;
            // Taking the system admin role away is as restricted as giving it.
            if (removeRoles.Contains(OosRoles.SystemAdmin, StringComparer.Ordinal) && !actor.IsSystemAdmin)
                return SystemAdminRole();
            foreach (var grant in addGrants)
                if (actor.RefuseGrant(grant, catalog) is { } grantRefused) return grantRefused;
        }

        if (!emailChanges && !accessChanges) return IdentityResult.Success;

        // ---- change, all or nothing
        await using var transaction = await db.Database.BeginTransactionAsync();

        if (emailChanges)
        {
            var result = await userManager.SetEmailAsync(user!, email);
            if (!result.Succeeded) return result;
        }

        // Add before removing, so a refused removal (the last system admin) leaves no half-done change behind.
        foreach (var role in addRoles)
            if (await permissions.AddUserToRoleAsync(id, role.Name) is { Succeeded: false } failed) return failed;
        foreach (var role in removeRoles)
            if (await permissions.RemoveUserFromRoleAsync(id, role) is { Succeeded: false } failed) return failed;
        foreach (var grant in addGrants)
            if (await permissions.GrantToUserAsync(id, grant) is { Succeeded: false } failed) return failed;
        foreach (var grant in removeGrants)
            if (await permissions.RevokeFromUserAsync(id, grant) is { Succeeded: false } failed) return failed;

        await transaction.CommitAsync();
        if (accessChanges)
            logger.LogInformation(
                "Access of {UserName} ({UserId}) changed by {ActorId}: roles +{AddedRoles} -{RemovedRoles}, " +
                "permissions +{AddedGrants} -{RemovedGrants}.",
                account.UserName, id, actor.Id, Names(addRoles.Select(r => r.Name)), Names(removeRoles),
                Names(addGrants), Names(removeGrants));
        return IdentityResult.Success;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> ResetPasswordAsync(string actorId, string id, string newPassword)
    {
        ArgumentNullException.ThrowIfNull(newPassword);
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        if (!actor.Holds(UserPermissions.ResetPasswords)) return ActorAccess.NotAllowed("reset passwords");
        var (user, account, refused) = await LoadInReachAsync(actor, id);
        if (refused is not null) return refused;

        // The reset token checks the new password against the rules and updates the security stamp.
        var token = await userManager.GeneratePasswordResetTokenAsync(user!);
        var result = await userManager.ResetPasswordAsync(user!, token, newPassword);
        if (result.Succeeded)
            logger.LogInformation("Password of {UserName} ({UserId}) reset by {ActorId}.", account!.UserName, id, actor.Id);
        return result;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> DisableAsync(string actorId, string id)
    {
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        if (!actor.Holds(UserPermissions.ManageAccounts)) return ActorAccess.NotAllowed("disable accounts");
        if (actor.Id == id)
            return AccountErrors.Fail(AccountErrors.OwnAccount, "You can't disable your own account.");
        var (user, account, refused) = await LoadInReachAsync(actor, id);
        if (refused is not null) return refused;

        // Lockout only applies to accounts that allow it, which accounts made outside UserManager may not.
        var result = await userManager.SetLockoutEnabledAsync(user!, true);
        if (result.Succeeded) result = await userManager.SetLockoutEndDateAsync(user!, DisabledUntil);
        if (result.Succeeded) result = await userManager.UpdateSecurityStampAsync(user!);
        if (result.Succeeded)
            logger.LogInformation("Account {UserName} ({UserId}) disabled by {ActorId}.", account!.UserName, id, actor.Id);
        return result;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> EnableAsync(string actorId, string id)
    {
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        if (!actor.Holds(UserPermissions.ManageAccounts)) return ActorAccess.NotAllowed("enable accounts");
        var (user, account, refused) = await LoadInReachAsync(actor, id);
        if (refused is not null) return refused;

        var result = await userManager.SetLockoutEndDateAsync(user!, null);
        if (result.Succeeded) result = await userManager.ResetAccessFailedCountAsync(user!);
        if (result.Succeeded)
            logger.LogInformation("Account {UserName} ({UserId}) enabled by {ActorId}.", account!.UserName, id, actor.Id);
        return result;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> SetDefaultRolesAsync(string actorId, IReadOnlyList<string> roleNames)
    {
        ArgumentNullException.ThrowIfNull(roleNames);
        var actor = await ActorAccess.LoadAsync(permissions, actorId);
        if (!actor.Holds(UserPermissions.ManageRoles)) return ActorAccess.NotAllowed("choose the default roles");

        var found = await FindRolesAsync(roleNames);
        if (found.Refused is not null) return found.Refused;
        // Only roles being added must be within reach: one already a default stays, and any can be taken away.
        var current = (await DefaultRolesAsync()).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var role in found.Roles)
        {
            if (role.Id == OosRoles.SystemAdminId)
                return AccountErrors.Fail(AccountErrors.SystemAdminDefault,
                    "The system admin role can't be given to every new account.");
            if (!current.Contains(role.Id) && await RoleInReachAsync(actor, role) is { } refused) return refused;
        }

        await defaultRoles.SetAsync(found.Roles.Select(r => r.Id).ToList());
        logger.LogInformation("Default roles set to {Roles} by {ActorId}.", Names(found.Roles.Select(r => r.Name)), actor.Id);
        return IdentityResult.Success;
    }

    // ---------------------------------------------------------------- reach

    /// <summary>Why the actor can't act on an account, or <c>null</c> if they can.</summary>
    private async Task<IdentityResult?> AccountInReachAsync(ActorAccess actor, UserAccount account)
    {
        if (account.IsSystemAdmin)
            return actor.IsSystemAdmin
                ? null
                : AccountErrors.Fail(AccountErrors.SystemAdminOnly, "Only a system admin can change a system admin's account.");

        var theirs = await permissions.GetPermissionsAsync(account.Id);
        return theirs.IsSubsetOf(actor.Permissions)
            ? null
            : AccountErrors.Fail(AccountErrors.OutOfReach,
                $"{account.UserName} has permissions you don't, so you can't change their account.");
    }

    /// <summary>Why the actor can't give a role, or <c>null</c> if they can.</summary>
    private async Task<IdentityResult?> RoleInReachAsync(ActorAccess actor, RoleInfo role)
    {
        if (role.Id == OosRoles.SystemAdminId)
            return actor.IsSystemAdmin ? null : SystemAdminRole();

        return actor.Covers(await permissions.GetRoleGrantsAsync(role.Name) ?? [], catalog)
            ? null
            : AccountErrors.Fail(AccountErrors.RoleOutOfReach,
                $"The {role.Name} role has permissions you don't, so you can't give it.");
    }

    /// <summary>
    /// The tracked user and how it reads, or why the actor can't change it: it doesn't exist, is a service account,
    /// or is out of the actor's reach.
    /// </summary>
    private async Task<(OosUser? User, UserAccount? Account, IdentityResult? Refused)> LoadInReachAsync(ActorAccess actor, string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        var account = await GetAsync(id);
        var user = account is null ? null : await userManager.FindByIdAsync(id);
        if (account is null || user is null)
            return (null, null, AccountErrors.Fail(AccountErrors.NotFound, "That account doesn't exist."));

        return await AccountInReachAsync(actor, account) is { } refused
            ? (null, null, refused)
            : (user, account, null);
    }

    // ---------------------------------------------------------------- data

    /// <summary>Every user but service accounts.</summary>
    private IQueryable<OosUser> People() =>
        db.Users.AsNoTracking().Where(u => (u.Flags & UserFlags.ServiceAccount) == 0);

    /// <summary>Role names by user id, for these users or (with <c>null</c>) every user.</summary>
    private async Task<Dictionary<string, List<string>>> RolesByUserAsync(IReadOnlyCollection<string>? userIds)
    {
        var rows = await (
                from userRole in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                where userIds == null || userIds.Contains(userRole.UserId)
                select new { userRole.UserId, role.Name })
            .ToListAsync();

        return rows
            .Where(r => r.Name is not null)
            .GroupBy(r => r.UserId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.Name!).Order(StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>Direct grants by user id, for these users or (with <c>null</c>) every user.</summary>
    private async Task<Dictionary<string, List<string>>> GrantsByUserAsync(IReadOnlyCollection<string>? userIds)
    {
        var rows = await db.UserClaims.AsNoTracking()
            .Where(c => c.ClaimType == PermissionGrants.ClaimType && c.ClaimValue != null)
            .Where(c => userIds == null || userIds.Contains(c.UserId))
            .Select(c => new { c.UserId, Grant = c.ClaimValue! })
            .ToListAsync();

        return rows
            .GroupBy(r => r.UserId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.Grant).Distinct().Order(StringComparer.Ordinal).ToList());
    }

    private async Task<List<RoleInfo>> AllRolesAsync() =>
        (await roleManager.Roles.AsNoTracking()
            .Where(r => r.Name != null)
            .Select(r => new { r.Id, r.Name })
            .ToListAsync())
        .Select(r => new RoleInfo(r.Id, r.Name!))
        .ToList();

    /// <summary>The roles with these names, or why not: a name that isn't a role.</summary>
    private async Task<(List<RoleInfo> Roles, IdentityResult? Refused)> FindRolesAsync(IEnumerable<string> names)
    {
        var all = await AllRolesAsync();
        var roles = new List<RoleInfo>();
        foreach (var name in names.Distinct(StringComparer.Ordinal))
        {
            if (all.FirstOrDefault(r => r.Name == name) is not { } role)
                return ([], AccountErrors.Fail(AccountErrors.UnknownRole, $"There's no role named \"{name}\"."));
            roles.Add(role);
        }
        return (roles, null);
    }

    /// <summary>
    /// The default roles that still exist. Unset, it's the staff role (if there is one). The system admin role is
    /// never one, even if it was stored.
    /// </summary>
    private async Task<List<RoleInfo>> DefaultRolesAsync()
    {
        var all = await AllRolesAsync();
        var ids = defaultRoles.Get();

        var roles = ids is null
            ? all.Where(r => r.Name == OosRoles.Staff)
            : all.Where(r => ids.Contains(r.Id, StringComparer.Ordinal));
        return roles.Where(r => r.Id != OosRoles.SystemAdminId).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static UserAccount ToAccount(OosUser user, IReadOnlyList<string>? roles, IReadOnlyList<string>? grants)
    {
        roles ??= [];
        var (status, lockedUntil) = StatusOf(user, DateTimeOffset.UtcNow);

        return new UserAccount(user.Id, user.UserName ?? string.Empty, user.Email, roles, grants ?? [], status,
            lockedUntil, user.TwoFactorEnabled, roles.Contains(OosRoles.SystemAdmin, StringComparer.Ordinal));
    }

    /// <summary>Whether an account can sign in, from its lockout end, and when a locked one unlocks.</summary>
    private static (AccountStatus Status, DateTimeOffset? LockedUntil) StatusOf(OosUser user, DateTimeOffset now) =>
        user.LockoutEnd switch
        {
            { } end when end >= DisabledUntil => (AccountStatus.Disabled, null),
            { } end when end > now => (AccountStatus.Locked, end),
            _ => (AccountStatus.Active, null),
        };

    // ---------------------------------------------------------------- small helpers

    /// <summary>
    /// Why an email address can't be saved, or <c>null</c> if it can. Identity only checks the format when emails
    /// must be unique, which they aren't here, so this does.
    /// </summary>
    private IdentityResult? CheckEmail(string? email) =>
        email is null || new EmailAddressAttribute().IsValid(email)
            ? null
            : IdentityResult.Failed(userManager.ErrorDescriber.InvalidEmail(email));

    private static IdentityResult SystemAdminRole() =>
        AccountErrors.Fail(AccountErrors.SystemAdminRole, "Only a system admin can give or take away the system admin role.");

    private static string Names(IEnumerable<string> names) =>
        string.Join(", ", names) is { Length: > 0 } text ? text : "none";

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
