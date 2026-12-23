// OpenOrderSystem.Core/Ui/Staff/Dashboard/Users/UsersController.cs

using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OpenOrderSystem.Core.Data.DataModels.V2.Auth;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Accounts;
using OpenOrderSystem.Core.Services.Accounts.Interfaces;
using OpenOrderSystem.Core.Services.Permissions.Authorization;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;
using OpenOrderSystem.Core.Services.UI.Nav;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Users;

/// <summary>
/// The dashboard's user pages: Accounts, the accounts people sign in with (service accounts are never shown), and
/// Roles, the named sets of permissions accounts are put in. Every rule lives in <see cref="IUserAccountService"/>
/// and <see cref="IRoleService"/>; this controller shows each user the actions they may take and the services'
/// refusals. The attributes only keep people out of actions they have no permission for at all.
/// </summary>
[OosUiActiveMode("run_oos")]
public class UsersController(
    IUserAccountService accounts,
    IRoleService roles,
    IPermissionCatalog catalog,
    SignInManager<OosUser> signInManager,
    IOptions<IdentityOptions> identityOptions)
    : Controller
{
    /// <summary>TempData key for the message shown after a change.</summary>
    public const string SavedMessageKey = "AccountsSaved";

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier)
                              ?? throw new InvalidOperationException("The signed-in user has no id.");

    // ---- Accounts ------------------------------------------------------------------------------------------------

    /// <summary>
    /// The accounts page: the accounts people sign in with, a tab (active, disabled or all), sort and page at a time
    /// (<see cref="AccountListState"/>), and the dialogs that change them.
    /// </summary>
    [HttpGet]
    [NavOwner(DashboardNav.Keys.UsersAccounts)]
    [RequiresAnyPermission(UserPermissions.CreateAccounts, UserPermissions.ResetPasswords,
        UserPermissions.ManageAccounts, UserPermissions.GrantAccess)]
    public async Task<IActionResult> Accounts() => await AccountsViewAsync(posted: null);

    /// <summary>Adds an account, in the chosen roles or (when the form had no role choices) the default roles.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [NavOwner(DashboardNav.Keys.UsersAccounts)]
    [RequiresPermission(UserPermissions.CreateAccounts)]
    public async Task<IActionResult> AddAccount(NewAccountDto dto)
    {
        if (!ModelState.IsValid) return await AccountsViewAsync(dto);

        var result = await accounts.CreateAsync(ActorId,
            new NewUserAccount(dto.UserName, dto.Email, dto.Password, dto.RolesShown ? dto.Roles : null));
        if (!result.Succeeded)
        {
            AddErrors(result);
            return await AccountsViewAsync(dto);
        }

        TempData[SavedMessageKey] = $"Account {dto.UserName.Trim()} added.";
        return RedirectToAction(nameof(Accounts), AccountListState.From(Request).RouteValues());
    }

    /// <summary>Changes the parts of an account the form showed: its email address, and its roles and permissions.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [NavOwner(DashboardNav.Keys.UsersAccounts)]
    [RequiresAnyPermission(UserPermissions.ManageAccounts, UserPermissions.GrantAccess)]
    public async Task<IActionResult> EditAccount(EditAccountDto dto)
    {
        if (!ModelState.IsValid) return await AccountsViewAsync(dto);

        var result = await accounts.UpdateAsync(ActorId, dto.Id, new UserAccountChanges(
            Email: dto.EmailShown ? dto.Email ?? string.Empty : null,
            Roles: dto.AccessShown ? dto.Roles : null,
            Grants: dto.AccessShown ? dto.Grants : null));
        if (!result.Succeeded)
        {
            AddErrors(result);
            return await AccountsViewAsync(dto);
        }

        await RefreshIfSelfAsync(dto.Id);
        TempData[SavedMessageKey] = $"{await NameOfAsync(dto.Id)} saved.";
        return RedirectToAction(nameof(Accounts), AccountListState.From(Request).RouteValues());
    }

    /// <summary>Sets a new password for an account.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [NavOwner(DashboardNav.Keys.UsersAccounts)]
    [RequiresPermission(UserPermissions.ResetPasswords)]
    public async Task<IActionResult> ResetPassword(ResetPasswordDto dto)
    {
        if (!ModelState.IsValid) return await AccountsViewAsync(dto);

        var result = await accounts.ResetPasswordAsync(ActorId, dto.Id, dto.Password);
        if (!result.Succeeded)
        {
            AddErrors(result);
            return await AccountsViewAsync(dto);
        }

        await RefreshIfSelfAsync(dto.Id);
        TempData[SavedMessageKey] = $"Password for {await NameOfAsync(dto.Id)} changed.";
        return RedirectToAction(nameof(Accounts), AccountListState.From(Request).RouteValues());
    }

    /// <summary>Disables an account: it can't sign in, and its sessions end.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [NavOwner(DashboardNav.Keys.UsersAccounts)]
    [RequiresPermission(UserPermissions.ManageAccounts)]
    public async Task<IActionResult> DisableAccount(string id)
    {
        var result = await accounts.DisableAsync(ActorId, id);
        if (!result.Succeeded)
        {
            AddErrors(result);
            return await AccountsViewAsync(posted: null);
        }

        TempData[SavedMessageKey] = $"{await NameOfAsync(id)} is disabled.";
        return RedirectToAction(nameof(Accounts), AccountListState.From(Request).RouteValues());
    }

    /// <summary>Enables a disabled account, or unlocks one locked after wrong passwords.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [NavOwner(DashboardNav.Keys.UsersAccounts)]
    [RequiresPermission(UserPermissions.ManageAccounts)]
    public async Task<IActionResult> EnableAccount(string id)
    {
        var result = await accounts.EnableAsync(ActorId, id);
        if (!result.Succeeded)
        {
            AddErrors(result);
            return await AccountsViewAsync(posted: null);
        }

        TempData[SavedMessageKey] = $"{await NameOfAsync(id)} can sign in again.";
        return RedirectToAction(nameof(Accounts), AccountListState.From(Request).RouteValues());
    }

    // ---- Roles ---------------------------------------------------------------------------------------------------

    /// <summary>The roles page: every role with its permissions, the dialogs that change them, and the default roles.</summary>
    [HttpGet]
    [NavOwner(DashboardNav.Keys.UsersRoles)]
    [RequiresPermission(UserPermissions.ManageRoles)]
    public async Task<IActionResult> Roles() => await RolesViewAsync(posted: null);

    /// <summary>Adds a role with its permissions.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [NavOwner(DashboardNav.Keys.UsersRoles)]
    [RequiresPermission(UserPermissions.ManageRoles)]
    public async Task<IActionResult> AddRole(NewRoleDto dto)
    {
        if (!ModelState.IsValid) return await RolesViewAsync(dto);

        var result = await roles.CreateAsync(ActorId, new NewUserRole(dto.Name, dto.Grants));
        if (!result.Succeeded)
        {
            AddRoleErrors(result, dto.Name);
            return await RolesViewAsync(dto);
        }

        TempData[SavedMessageKey] = $"Role {RoleNames.Display(RoleNames.Normalize(dto.Name) ?? dto.Name)} added.";
        return RedirectToAction(nameof(Roles));
    }

    /// <summary>Renames a role and changes its permissions.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [NavOwner(DashboardNav.Keys.UsersRoles)]
    [RequiresPermission(UserPermissions.ManageRoles)]
    public async Task<IActionResult> EditRole(EditRoleDto dto)
    {
        if (!ModelState.IsValid) return await RolesViewAsync(dto);

        var result = await roles.UpdateAsync(ActorId, dto.Id, new UserRoleChanges(dto.Name, dto.Grants));
        if (!result.Succeeded)
        {
            AddRoleErrors(result, dto.Name);
            return await RolesViewAsync(dto);
        }

        TempData[SavedMessageKey] = $"{RoleNames.Display(RoleNames.Normalize(dto.Name) ?? dto.Name)} saved.";
        return RedirectToAction(nameof(Roles));
    }

    /// <summary>Deletes a role. Its members lose its permissions.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [NavOwner(DashboardNav.Keys.UsersRoles)]
    [RequiresPermission(UserPermissions.ManageRoles)]
    public async Task<IActionResult> DeleteRole(string id)
    {
        var name = (await roles.ListAsync()).FirstOrDefault(r => r.Id == id)?.Name;
        var result = await roles.DeleteAsync(ActorId, id);
        if (!result.Succeeded)
        {
            AddRoleErrors(result);
            return await RolesViewAsync(posted: null);
        }

        TempData[SavedMessageKey] = $"{(name is null ? "The role" : RoleNames.Display(name))} deleted.";
        return RedirectToAction(nameof(Roles));
    }

    /// <summary>Chooses the roles new accounts get when nobody picks theirs.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [NavOwner(DashboardNav.Keys.UsersRoles)]
    [RequiresPermission(UserPermissions.ManageRoles)]
    public async Task<IActionResult> DefaultRoles(DefaultRolesDto dto)
    {
        var result = await accounts.SetDefaultRolesAsync(ActorId, dto.Roles);
        if (!result.Succeeded)
        {
            AddRoleErrors(result);
            return await RolesViewAsync(dto);
        }

        TempData[SavedMessageKey] = "Default roles saved.";
        return RedirectToAction(nameof(Roles));
    }

    // ---- Helpers -------------------------------------------------------------------------------------------------

    /// <summary>The accounts page, with a form that failed shown again in its dialog.</summary>
    private async Task<IActionResult> AccountsViewAsync(object? posted)
    {
        var actorId = ActorId;
        var state = AccountListState.From(Request);
        var list = await accounts.QueryAsync(state.ToQuery());
        var page = new AccountsPage(
            List: list,
            State: state with { Page = list.Page },
            Access: await accounts.GetAccessAsync(actorId, list.Items),
            PermissionNames: catalog.Permissions.ToDictionary(p => p.Key, p => p.DisplayName, StringComparer.Ordinal),
            CurrentUserId: actorId,
            PasswordRules: AccountText.PasswordRules(identityOptions.Value.Password),
            Posted: posted);
        return View(nameof(Accounts), page);
    }

    /// <summary>The roles page, with a form that failed shown again in its dialog.</summary>
    private async Task<IActionResult> RolesViewAsync(object? posted)
    {
        var page = new RolesPage(
            Rows: await roles.ListAsync(),
            Access: await roles.GetAccessAsync(ActorId),
            DefaultRoles: await accounts.GetDefaultRolesAsync(),
            PermissionNames: catalog.Permissions.ToDictionary(p => p.Key, p => p.DisplayName, StringComparer.Ordinal),
            Posted: posted);
        return View(nameof(Roles), page);
    }

    /// <summary>Puts a name error beside the name field; the rest go above the form.</summary>
    /// <param name="result">The refusal.</param>
    /// <param name="typedName">The name as typed, for Identity's taken-name message, which shows the stored form.</param>
    private void AddRoleErrors(IdentityResult result, string? typedName = null)
    {
        foreach (var error in result.Errors)
        {
            var (field, text) = error.Code switch
            {
                "DuplicateRoleName" => (nameof(NewRoleDto.Name),
                    $"There's already a role named {RoleNames.Display(RoleNames.Normalize(typedName) ?? typedName ?? "that")}."),
                "InvalidRoleName" or AccountErrors.InvalidRoleName => (nameof(NewRoleDto.Name), error.Description),
                _ => (string.Empty, error.Description),
            };
            ModelState.AddModelError(field, text);
        }
    }

    /// <summary>
    /// Puts each error under the field it's about, so the dialog shows it beside that field; the rest go above the
    /// form.
    /// </summary>
    private void AddErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
            ModelState.AddModelError(FieldOf(error.Code), error.Description);
    }

    private static string FieldOf(string code) => code switch
    {
        "DuplicateUserName" or "InvalidUserName" => nameof(NewAccountDto.UserName),
        "InvalidEmail" or "DuplicateEmail" => nameof(NewAccountDto.Email),
        _ when code.StartsWith("Password", StringComparison.Ordinal) => nameof(NewAccountDto.Password),
        _ => string.Empty,
    };

    /// <summary>
    /// Changing an account ends its other sessions at their next stamp check, including this one when it's the
    /// user's own; signing in again now keeps them signed in.
    /// </summary>
    private async Task RefreshIfSelfAsync(string id)
    {
        if (id != ActorId) return;
        if (await signInManager.UserManager.FindByIdAsync(id) is { } me)
            await signInManager.RefreshSignInAsync(me);
    }

    private async Task<string> NameOfAsync(string id) =>
        (await accounts.GetAsync(id))?.UserName ?? "The account";

    /// <summary>Everything the accounts page shows.</summary>
    /// <param name="List">The page of accounts shown, and the counts for the tabs and pager.</param>
    /// <param name="State">The tab, sort and page shown, for links and for each form to carry.</param>
    /// <param name="Access">What the signed-in user may do, which decides the buttons and dialog sections.</param>
    /// <param name="PermissionNames">Every declared permission's display name, by key.</param>
    /// <param name="CurrentUserId">The signed-in user.</param>
    /// <param name="PasswordRules">The password rules, as a hint under each password field.</param>
    /// <param name="Posted">
    /// The form that failed (<see cref="NewAccountDto"/>, <see cref="EditAccountDto"/> or
    /// <see cref="ResetPasswordDto"/>), shown again in its dialog with its errors; <c>null</c> otherwise.
    /// </param>
    public sealed record AccountsPage(
        AccountList List,
        AccountListState State,
        AccountAccess Access,
        IReadOnlyDictionary<string, string> PermissionNames,
        string CurrentUserId,
        string PasswordRules,
        object? Posted)
    {
        /// <summary>The accounts on this page.</summary>
        public IReadOnlyList<UserAccount> Rows => List.Items;

        /// <summary>Whether the user can act on this account at all.</summary>
        public bool CanReach(UserAccount account) => Access.ReachableAccounts.Contains(account.Id);

        /// <summary>Whether the user can change this account's roles and permissions.</summary>
        public bool CanChangeAccess(UserAccount account) =>
            Access.CanGrant && CanReach(account) && account.Id != CurrentUserId;

        /// <summary>Whether the edit dialog has anything the user can change.</summary>
        public bool CanEdit(UserAccount account) => CanReach(account) && (Access.CanManage || CanChangeAccess(account));

        /// <summary>A permission's display name, or the grant itself (a wildcard, or one no longer declared).</summary>
        public string PermissionName(string grant) => AccountText.Permission(grant, PermissionNames);
    }

    /// <summary>Everything the roles page shows.</summary>
    /// <param name="Rows">Every role, by name.</param>
    /// <param name="Access">What the signed-in user may do, which decides the buttons and dialog sections.</param>
    /// <param name="DefaultRoles">The names of the roles new accounts get.</param>
    /// <param name="PermissionNames">Every declared permission's display name, by key.</param>
    /// <param name="Posted">
    /// The form that failed (<see cref="NewRoleDto"/>, <see cref="EditRoleDto"/> or <see cref="DefaultRolesDto"/>),
    /// shown again with its errors; <c>null</c> otherwise.
    /// </param>
    public sealed record RolesPage(
        IReadOnlyList<UserRole> Rows,
        RoleAccess Access,
        IReadOnlyList<string> DefaultRoles,
        IReadOnlyDictionary<string, string> PermissionNames,
        object? Posted)
    {
        /// <summary>Whether the user can change or delete this role.</summary>
        public bool CanChange(UserRole role) => Access.ReachableRoles.Contains(role.Id);

        /// <summary>Whether new accounts get this role.</summary>
        public bool IsDefault(UserRole role) => DefaultRoles.Contains(role.Name, StringComparer.Ordinal);

        /// <summary>A permission's display name; a wildcard reads "Everything in orders".</summary>
        public string PermissionName(string grant) => AccountText.Permission(grant, PermissionNames);
    }
}
