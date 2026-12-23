using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Auth;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Accounts;
using OpenOrderSystem.Core.Services.Accounts.Interfaces;
using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Tests.Services.Accounts;

/// <summary>
/// <see cref="UserAccountService"/> with real Identity on a migrated SQLite database, and the default roles kept in
/// memory.
/// The cast:
/// <list type="bullet">
/// <item>root: system admin;</item>
/// <item>alice: admin, every permission in the test catalog;</item>
/// <item>bob: manager, can add accounts and reset passwords, plus orders and the terminal;</item>
/// <item>dave: staff, the terminal only;</item>
/// <item>erin: no roles; direct grants of Grant roles and permissions and Manage orders;</item>
/// <item>one service account.</item>
/// </list>
/// </summary>
public sealed class UserAccountServiceTests : IAsyncLifetime
{
    private const string Password = "secret-123";

    private static readonly string[] Declared =
    [
        UserPermissions.CreateAccounts, UserPermissions.ResetPasswords, UserPermissions.ManageAccounts,
        UserPermissions.GrantAccess, UserPermissions.ManageRoles, OrderingPermissions.ManageOrders,
        CatalogPermissions.ManageCatalog, TerminalPermissions.ViewOrderTerminal,
    ];

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private ServiceProvider _services = null!;
    private string _root = null!, _alice = null!, _bob = null!, _dave = null!, _erin = null!, _service = null!;

    public async Task InitializeAsync()
    {
        _connection.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddDataProtection();
        services.AddDbContext<SqliteOosDbContext>(o => o.UseSqlite(_connection));
        services.AddScoped<OosDbContext>(sp => sp.GetRequiredService<SqliteOosDbContext>());
        services.AddSingleton<IDefaultRolesStore, MemoryDefaultRoles>();
        services.AddIdentityCore<OosUser>(o =>
            {
                o.Password.RequireUppercase = false;
                o.Password.RequireLowercase = false;
                o.Password.RequiredLength = 8;
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<OosDbContext>()
            .AddDefaultTokenProviders();
        services.Replace(ServiceDescriptor.Scoped<UserManager<OosUser>, OosUserManager>());
        services.Replace(ServiceDescriptor.Scoped<RoleManager<IdentityRole>, OosRoleManager>());
        services.AddSingleton<IPermissionCatalog>(new Catalog(Declared));
        services.AddScoped<IPermissionService, IdentityPermissionService>();
        services.AddScoped<IUserAccountService, UserAccountService>();
        _services = services.BuildServiceProvider();

        await using var scope = _services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        await sp.GetRequiredService<OosDbContext>().Database.MigrateAsync();

        var roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
        await roles.CreateAsync(new IdentityRole(OosRoles.SystemAdmin) { Id = OosRoles.SystemAdminId });
        foreach (var name in new[] { OosRoles.Admin, OosRoles.Manager, OosRoles.Staff })
            await roles.CreateAsync(new IdentityRole(name));

        var permissions = sp.GetRequiredService<IPermissionService>();
        foreach (var key in Declared)
            await GrantAsync(permissions.GrantToRoleAsync(OosRoles.Admin, key));
        foreach (var key in new[]
                 {
                     UserPermissions.CreateAccounts, UserPermissions.ResetPasswords, OrderingPermissions.ManageOrders,
                     TerminalPermissions.ViewOrderTerminal,
                 })
            await GrantAsync(permissions.GrantToRoleAsync(OosRoles.Manager, key));
        await GrantAsync(permissions.GrantToRoleAsync(OosRoles.Staff, TerminalPermissions.ViewOrderTerminal));

        var users = sp.GetRequiredService<UserManager<OosUser>>();
        _root = await AddUserAsync(users, "root", OosRoles.SystemAdmin);
        _alice = await AddUserAsync(users, "alice", OosRoles.Admin);
        _bob = await AddUserAsync(users, "bob", OosRoles.Manager);
        _dave = await AddUserAsync(users, "dave", OosRoles.Staff);
        _erin = await AddUserAsync(users, "erin", null);
        await GrantAsync(permissions.GrantToUserAsync(_erin, UserPermissions.GrantAccess));
        await GrantAsync(permissions.GrantToUserAsync(_erin, OrderingPermissions.ManageOrders));

        // Service accounts are inserted directly, as the API key manager will (UserManager refuses their names).
        var db = sp.GetRequiredService<OosDbContext>();
        var serviceUser = OosUser.CreateSystemUser(new ApiKey
        {
            Id = "k1234567", SecretHash = new string('0', 64), Name = "Kiosk bridge",
            CreatedAt = DateTimeOffset.UtcNow, CreatedById = _root,
        });
        db.Users.Add(serviceUser);
        await db.SaveChangesAsync();
        _service = serviceUser.Id;
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        _connection.Dispose();
    }

    private static async Task GrantAsync(Task<IdentityResult> grant) => Assert.True((await grant).Succeeded);

    private static async Task<string> AddUserAsync(UserManager<OosUser> users, string name, string? role)
    {
        var user = new OosUser { UserName = name };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        if (role is not null) Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user.Id;
    }

    /// <summary>Runs <paramref name="act"/> with a fresh scope, as each request gets.</summary>
    private async Task<T> With<T>(Func<IUserAccountService, Task<T>> act)
    {
        await using var scope = _services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<IUserAccountService>());
    }

    private async Task<IReadOnlySet<string>> PermissionsOfAsync(string id)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPermissionService>().GetPermissionsAsync(id);
    }

    private static void AssertFailed(IdentityResult result, string code) =>
        Assert.Contains(result.Errors, e => e.Code == code);

    private static void AssertSucceeded(IdentityResult result) =>
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Description}")));

    private Task<IdentityResult> AddAsync(string actor, string name, IReadOnlyList<string>? roles = null) =>
        With(s => s.CreateAsync(actor, new NewUserAccount(name, null, Password, roles)));

    // ---- listing -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Service_accounts_are_never_listed()
    {
        var accounts = await With(s => s.ListAsync());

        Assert.Equal(["alice", "bob", "dave", "erin", "root"], accounts.Select(a => a.UserName));
        Assert.Null(await With(s => s.GetAsync(_service)));
    }

    [Fact]
    public async Task Service_accounts_cant_be_changed()
    {
        AssertFailed(await With(s => s.DisableAsync(_root, _service)), AccountErrors.NotFound);
        AssertFailed(await With(s => s.ResetPasswordAsync(_root, _service, Password)), AccountErrors.NotFound);
        AssertFailed(await With(s => s.UpdateAsync(_root, _service, new UserAccountChanges("a@b.c"))),
            AccountErrors.NotFound);
    }

    [Fact]
    public async Task Accounts_show_their_roles_direct_grants_and_whether_they_are_system_admins()
    {
        var root = await With(s => s.GetAsync(_root));
        var erin = await With(s => s.GetAsync(_erin));

        Assert.Equal([OosRoles.SystemAdmin], root!.Roles);
        Assert.True(root.IsSystemAdmin);
        Assert.False((await With(s => s.GetAsync(_alice)))!.IsSystemAdmin);
        Assert.Empty(erin!.Roles);
        Assert.Equal([OrderingPermissions.ManageOrders, UserPermissions.GrantAccess], erin.DirectGrants);
    }

    // ---- tabs, sorting and pages ---------------------------------------------------------------------------------

    private async Task DisableAsync(string id) => AssertSucceeded(await With(s => s.DisableAsync(_root, id)));

    private async Task LockAsync(string id)
    {
        await using var scope = _services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<OosUser>>();
        await users.SetLockoutEndDateAsync((await users.FindByIdAsync(id))!, DateTimeOffset.UtcNow.AddMinutes(5));
    }

    [Fact]
    public async Task The_active_tab_includes_locked_accounts_and_the_disabled_tab_only_disabled_ones()
    {
        await DisableAsync(_dave);
        await LockAsync(_bob);

        var active = await With(s => s.QueryAsync(new AccountQuery(AccountFilter.Active)));
        var disabled = await With(s => s.QueryAsync(new AccountQuery(AccountFilter.Disabled)));
        var all = await With(s => s.QueryAsync(new AccountQuery(AccountFilter.All)));

        Assert.Equal(["alice", "bob", "erin", "root"], active.Items.Select(a => a.UserName));
        Assert.Equal(["dave"], disabled.Items.Select(a => a.UserName));
        Assert.Equal(5, all.Items.Count);
        Assert.Equal((4, 1, 5), (active.ActiveCount, active.DisabledCount, active.AllCount));
        Assert.Equal(1, disabled.MatchCount);
    }

    [Fact]
    public async Task Lists_sort_by_name_either_way_or_by_email_with_no_email_last()
    {
        AssertSucceeded(await With(s => s.UpdateAsync(_root, _erin, new UserAccountChanges("a@example.com"))));
        AssertSucceeded(await With(s => s.UpdateAsync(_root, _bob, new UserAccountChanges("b@example.com"))));

        var down = await With(s => s.QueryAsync(new AccountQuery(Sort: AccountSort.NameDescending)));
        var byEmail = await With(s => s.QueryAsync(new AccountQuery(Sort: AccountSort.Email)));

        Assert.Equal(["root", "erin", "dave", "bob", "alice"], down.Items.Select(a => a.UserName));
        Assert.Equal(["erin", "bob", "alice", "dave", "root"], byEmail.Items.Select(a => a.UserName));
    }

    [Fact]
    public async Task Lists_come_a_page_at_a_time_and_a_page_past_the_end_gives_the_last()
    {
        var second = await With(s => s.QueryAsync(new AccountQuery(Page: 2, PageSize: 2)));
        var past = await With(s => s.QueryAsync(new AccountQuery(Page: 9, PageSize: 2)));

        Assert.Equal(["dave", "erin"], second.Items.Select(a => a.UserName));
        Assert.Equal((2, 3, 5), (second.Page, second.PageCount, second.MatchCount));
        Assert.Equal(3, past.Page);
        Assert.Equal(["root"], past.Items.Select(a => a.UserName));
        Assert.Equal([OosRoles.SystemAdmin], past.Items[0].Roles);
    }

    [Fact]
    public async Task An_empty_tab_has_one_empty_page()
    {
        var disabled = await With(s => s.QueryAsync(new AccountQuery(AccountFilter.Disabled, Page: 3)));

        Assert.Empty(disabled.Items);
        Assert.Equal((1, 1), (disabled.Page, disabled.PageCount));
    }

    [Fact]
    public async Task Reach_is_only_worked_out_for_the_accounts_asked_about()
    {
        var dave = (await With(s => s.GetAsync(_dave)))!;

        var access = await With(s => s.GetAccessAsync(_bob, [dave]));

        Assert.Equal(new HashSet<string> { _dave }, access.ReachableAccounts);
    }

    // ---- access --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Access_shows_a_manager_only_their_actions_and_the_accounts_below_them()
    {
        var access = await With(async s => await s.GetAccessAsync(_bob, await s.ListAsync()));

        Assert.True(access.CanCreate);
        Assert.True(access.CanResetPasswords);
        Assert.False(access.CanManage);
        Assert.False(access.CanGrant);
        Assert.Empty(access.AssignableRoles);
        Assert.Empty(access.GrantablePermissions);
        Assert.Equal([OosRoles.Staff], access.DefaultRoles);
        Assert.True(access.CanCreateNow);
        Assert.Equal(new HashSet<string> { _bob, _dave }, access.ReachableAccounts);
    }

    [Fact]
    public async Task Access_lists_the_roles_and_permissions_one_can_give()
    {
        var alice = await With(async s => await s.GetAccessAsync(_alice, await s.ListAsync()));
        var erin = await With(async s => await s.GetAccessAsync(_erin, await s.ListAsync()));
        var root = await With(async s => await s.GetAccessAsync(_root, await s.ListAsync()));

        Assert.Equal([OosRoles.Admin, OosRoles.Manager, OosRoles.Staff], alice.AssignableRoles);
        Assert.Equal(Declared.Order(), alice.GrantablePermissions.Select(p => p.Key).Order());
        Assert.DoesNotContain(_root, alice.ReachableAccounts);

        Assert.Empty(erin.AssignableRoles);
        Assert.Equal([OrderingPermissions.ManageOrders, UserPermissions.GrantAccess],
            erin.GrantablePermissions.Select(p => p.Key).Order());
        Assert.False(erin.CanCreateNow);

        Assert.Contains(OosRoles.SystemAdmin, root.AssignableRoles);
        Assert.Contains(_root, root.ReachableAccounts);
    }

    // ---- adding --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_account_is_added_with_its_roles()
    {
        AssertSucceeded(await With(s => s.CreateAsync(_alice,
            new NewUserAccount(" carol ", "carol@example.com", Password, [OosRoles.Manager]))));

        var carol = (await With(s => s.ListAsync())).Single(a => a.UserName == "carol");
        Assert.Equal("carol@example.com", carol.Email);
        Assert.Equal([OosRoles.Manager], carol.Roles);
        Assert.Equal(AccountStatus.Active, carol.Status);
    }

    [Fact]
    public async Task Adding_needs_the_create_permission()
    {
        AssertFailed(await AddAsync(_dave, "carol"), AccountErrors.NotAllowed);
    }

    [Fact]
    public async Task Without_grant_access_an_account_gets_the_default_roles()
    {
        AssertSucceeded(await AddAsync(_bob, "carol"));

        Assert.Equal([OosRoles.Staff], (await With(s => s.ListAsync())).Single(a => a.UserName == "carol").Roles);
    }

    [Fact]
    public async Task Choosing_roles_needs_grant_access_and_saves_nothing_when_refused()
    {
        AssertFailed(await AddAsync(_bob, "carol", [OosRoles.Staff]), AccountErrors.NotAllowed);

        Assert.DoesNotContain(await With(s => s.ListAsync()), a => a.UserName == "carol");
    }

    [Fact]
    public async Task Default_roles_above_the_actor_stop_them_adding_accounts()
    {
        AssertSucceeded(await With(s => s.SetDefaultRolesAsync(_alice, [OosRoles.Admin])));

        AssertFailed(await AddAsync(_bob, "carol"), AccountErrors.DefaultRolesOutOfReach);
        Assert.False((await With(async s => await s.GetAccessAsync(_bob, await s.ListAsync()))).CanCreateNow);
        Assert.DoesNotContain(await With(s => s.ListAsync()), a => a.UserName == "carol");
    }

    [Fact]
    public async Task Nobody_adds_an_account_with_a_role_above_them()
    {
        AssertFailed(await AddAsync(_erin, "carol", [OosRoles.Manager]), AccountErrors.NotAllowed);
        // With Add accounts, erin still lacks the terminal permission the manager role has.
        await GrantAsync(GrantToUserAsync(_erin, UserPermissions.CreateAccounts));
        AssertFailed(await AddAsync(_erin, "carol", [OosRoles.Manager]), AccountErrors.RoleOutOfReach);
        AssertFailed(await AddAsync(_alice, "carol", [OosRoles.SystemAdmin]), AccountErrors.SystemAdminRole);
    }

    [Fact]
    public async Task A_weak_password_or_taken_name_is_refused_with_identitys_errors()
    {
        AssertFailed(await With(s => s.CreateAsync(_alice, new NewUserAccount("carol", null, "short", []))),
            "PasswordTooShort");
        AssertFailed(await AddAsync(_alice, "bob", []), "DuplicateUserName");
    }

    [Fact]
    public async Task Service_account_names_cant_be_used_for_people()
    {
        AssertFailed(await AddAsync(_root, "srv:kiosk:k1", []), "InvalidUserName");
    }

    [Fact]
    public async Task An_unknown_role_saves_nothing()
    {
        AssertFailed(await AddAsync(_alice, "carol", [OosRoles.Staff, "no-such-role"]), AccountErrors.UnknownRole);

        Assert.DoesNotContain(await With(s => s.ListAsync()), a => a.UserName == "carol");
    }

    // ---- default roles -------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_default_roles_start_as_staff_and_can_be_changed()
    {
        Assert.Equal([OosRoles.Staff], await With(s => s.GetDefaultRolesAsync()));

        AssertSucceeded(await With(s => s.SetDefaultRolesAsync(_alice, [OosRoles.Manager, OosRoles.Staff])));

        Assert.Equal([OosRoles.Manager, OosRoles.Staff], await With(s => s.GetDefaultRolesAsync()));
    }

    [Fact]
    public async Task Setting_the_default_roles_needs_manage_roles_and_real_roles()
    {
        AssertFailed(await With(s => s.SetDefaultRolesAsync(_bob, [OosRoles.Staff])), AccountErrors.NotAllowed);
        AssertFailed(await With(s => s.SetDefaultRolesAsync(_root, [OosRoles.SystemAdmin])),
            AccountErrors.SystemAdminDefault);
        AssertFailed(await With(s => s.SetDefaultRolesAsync(_alice, ["no-such-role"])), AccountErrors.UnknownRole);
    }

    [Fact]
    public async Task The_default_roles_follow_a_renamed_role_and_skip_a_deleted_one()
    {
        AssertSucceeded(await With(s => s.SetDefaultRolesAsync(_alice, [OosRoles.Manager, OosRoles.Staff])));

        await using (var scope = _services.CreateAsyncScope())
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var staff = await roles.FindByNameAsync(OosRoles.Staff);
            await roles.SetRoleNameAsync(staff!, "crew");
            await roles.UpdateAsync(staff!);
            await roles.DeleteAsync((await roles.FindByNameAsync(OosRoles.Manager))!);
        }

        Assert.Equal(["crew"], await With(s => s.GetDefaultRolesAsync()));
    }

    // ---- roles ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Roles_are_changed_to_the_given_set()
    {
        AssertSucceeded(await With(s => s.UpdateAsync(_alice, _bob,
            new UserAccountChanges(Roles: [OosRoles.Staff, OosRoles.Admin]))));

        Assert.Equal([OosRoles.Admin, OosRoles.Staff], (await With(s => s.GetAsync(_bob)))!.Roles);
    }

    [Fact]
    public async Task Nobody_changes_their_own_roles_or_permissions()
    {
        AssertFailed(await With(s => s.UpdateAsync(_alice, _alice, new UserAccountChanges(Roles: []))),
            AccountErrors.OwnAccess);
        AssertFailed(await With(s => s.UpdateAsync(_erin, _erin, new UserAccountChanges(Grants: []))),
            AccountErrors.OwnAccess);
    }

    [Fact]
    public async Task Unchanged_roles_and_grants_on_your_own_account_are_fine()
    {
        AssertSucceeded(await With(s => s.UpdateAsync(_alice, _alice,
            new UserAccountChanges("alice@example.com", [OosRoles.Admin], []))));
    }

    [Fact]
    public async Task Only_a_system_admin_gives_or_takes_away_the_system_admin_role()
    {
        AssertFailed(await With(s => s.UpdateAsync(_alice, _bob, new UserAccountChanges(Roles: [OosRoles.SystemAdmin]))),
            AccountErrors.SystemAdminRole);
        AssertSucceeded(await With(s => s.UpdateAsync(_root, _bob, new UserAccountChanges(Roles: [OosRoles.SystemAdmin]))));
        Assert.True((await With(s => s.GetAsync(_bob)))!.IsSystemAdmin);

        AssertFailed(await With(s => s.UpdateAsync(_alice, _bob, new UserAccountChanges(Roles: []))),
            AccountErrors.SystemAdminOnly);
    }

    [Fact]
    public async Task Changing_roles_needs_grant_access()
    {
        AssertFailed(await With(s => s.UpdateAsync(_bob, _dave, new UserAccountChanges(Roles: []))),
            AccountErrors.NotAllowed);
    }

    [Fact]
    public async Task Nobody_gives_a_role_with_permissions_they_lack()
    {
        await GrantAsync(GrantToUserAsync(_erin, TerminalPermissions.ViewOrderTerminal));

        AssertFailed(await With(s => s.UpdateAsync(_erin, _dave, new UserAccountChanges(Roles: [OosRoles.Manager]))),
            AccountErrors.RoleOutOfReach);
        Assert.Equal([OosRoles.Staff], (await With(s => s.GetAsync(_dave)))!.Roles);
    }

    // ---- direct grants -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_permission_is_given_and_taken_away_without_a_role()
    {
        AssertSucceeded(await With(s => s.UpdateAsync(_alice, _dave,
            new UserAccountChanges(Grants: [CatalogPermissions.ManageCatalog]))));

        Assert.Equal([CatalogPermissions.ManageCatalog], (await With(s => s.GetAsync(_dave)))!.DirectGrants);
        Assert.Contains(CatalogPermissions.ManageCatalog, await PermissionsOfAsync(_dave));

        AssertSucceeded(await With(s => s.UpdateAsync(_alice, _dave, new UserAccountChanges(Grants: []))));

        Assert.Empty((await With(s => s.GetAsync(_dave)))!.DirectGrants);
        Assert.DoesNotContain(CatalogPermissions.ManageCatalog, await PermissionsOfAsync(_dave));
    }

    [Fact]
    public async Task Leaving_grants_out_keeps_them()
    {
        AssertSucceeded(await With(s => s.UpdateAsync(_alice, _erin, new UserAccountChanges(Roles: [OosRoles.Staff]))));

        Assert.Equal(2, (await With(s => s.GetAsync(_erin)))!.DirectGrants.Count);
    }

    [Fact]
    public async Task Nobody_gives_a_permission_they_lack()
    {
        await GrantAsync(GrantToUserAsync(_erin, TerminalPermissions.ViewOrderTerminal));

        AssertFailed(await With(s => s.UpdateAsync(_erin, _dave,
            new UserAccountChanges(Grants: [CatalogPermissions.ManageCatalog]))), AccountErrors.GrantOutOfReach);
        AssertSucceeded(await With(s => s.UpdateAsync(_erin, _dave,
            new UserAccountChanges(Grants: [OrderingPermissions.ManageOrders]))));
    }

    [Fact]
    public async Task Only_a_system_admin_gives_a_wildcard()
    {
        AssertFailed(await With(s => s.UpdateAsync(_alice, _dave, new UserAccountChanges(Grants: ["orders.*"]))),
            AccountErrors.GrantOutOfReach);
        AssertSucceeded(await With(s => s.UpdateAsync(_root, _dave, new UserAccountChanges(Grants: ["orders.*"]))));

        Assert.Contains(OrderingPermissions.ManageOrders, await PermissionsOfAsync(_dave));
    }

    [Fact]
    public async Task An_unknown_permission_is_refused()
    {
        AssertFailed(await With(s => s.UpdateAsync(_alice, _dave, new UserAccountChanges(Grants: ["no.such"]))),
            AccountErrors.UnknownPermission);
        AssertFailed(await With(s => s.UpdateAsync(_alice, _dave, new UserAccountChanges(Grants: ["Not A Key"]))),
            AccountErrors.UnknownPermission);
    }

    // ---- reach ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Nobody_acts_on_an_account_with_permissions_they_lack()
    {
        AssertFailed(await With(s => s.ResetPasswordAsync(_bob, _alice, "another-123")), AccountErrors.OutOfReach);
        // Erin lacks the terminal permission dave's staff role has.
        AssertFailed(await With(s => s.UpdateAsync(_erin, _dave, new UserAccountChanges(Grants: []))),
            AccountErrors.OutOfReach);
    }

    [Fact]
    public async Task Only_a_system_admin_changes_a_system_admins_account()
    {
        AssertFailed(await With(s => s.ResetPasswordAsync(_alice, _root, "another-123")), AccountErrors.SystemAdminOnly);
        AssertFailed(await With(s => s.DisableAsync(_alice, _root)), AccountErrors.SystemAdminOnly);
        AssertFailed(await With(s => s.UpdateAsync(_alice, _root, new UserAccountChanges("x@example.com"))),
            AccountErrors.SystemAdminOnly);
    }

    // ---- email and password --------------------------------------------------------------------------------------

    [Fact]
    public async Task An_email_is_set_and_removed()
    {
        AssertSucceeded(await With(s => s.UpdateAsync(_alice, _bob, new UserAccountChanges("bob@example.com"))));
        Assert.Equal("bob@example.com", (await With(s => s.GetAsync(_bob)))!.Email);

        AssertSucceeded(await With(s => s.UpdateAsync(_alice, _bob, new UserAccountChanges(""))));
        Assert.Null((await With(s => s.GetAsync(_bob)))!.Email);
    }

    [Fact]
    public async Task Changing_an_email_needs_manage_accounts()
    {
        AssertFailed(await With(s => s.UpdateAsync(_erin, _erin, new UserAccountChanges("erin@example.com"))),
            AccountErrors.NotAllowed);
    }

    [Fact]
    public async Task A_refused_email_changes_nothing_else()
    {
        AssertFailed(await With(s => s.UpdateAsync(_alice, _bob,
            new UserAccountChanges("not an email", [OosRoles.Staff]))), "InvalidEmail");

        var bob = await With(s => s.GetAsync(_bob));
        Assert.Null(bob!.Email);
        Assert.Equal([OosRoles.Manager], bob.Roles);
    }

    [Fact]
    public async Task A_password_is_reset_without_the_old_one()
    {
        AssertSucceeded(await With(s => s.ResetPasswordAsync(_bob, _dave, "another-123")));

        await using var scope = _services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<OosUser>>();
        var dave = await users.FindByIdAsync(_dave);
        Assert.True(await users.CheckPasswordAsync(dave!, "another-123"));
        Assert.False(await users.CheckPasswordAsync(dave!, Password));
    }

    [Fact]
    public async Task Resetting_a_password_needs_its_permission()
    {
        AssertFailed(await With(s => s.ResetPasswordAsync(_erin, _erin, "another-123")), AccountErrors.NotAllowed);
    }

    // ---- disabling -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_disabled_account_is_locked_out_until_enabled()
    {
        AssertSucceeded(await With(s => s.DisableAsync(_alice, _bob)));
        Assert.Equal(AccountStatus.Disabled, (await With(s => s.GetAsync(_bob)))!.Status);
        Assert.True(await IsLockedOutAsync(_bob));

        AssertSucceeded(await With(s => s.EnableAsync(_alice, _bob)));
        Assert.Equal(AccountStatus.Active, (await With(s => s.GetAsync(_bob)))!.Status);
        Assert.False(await IsLockedOutAsync(_bob));
    }

    [Fact]
    public async Task Disabling_needs_manage_accounts()
    {
        AssertFailed(await With(s => s.DisableAsync(_bob, _dave)), AccountErrors.NotAllowed);
        AssertFailed(await With(s => s.EnableAsync(_bob, _dave)), AccountErrors.NotAllowed);
    }

    [Fact]
    public async Task Nobody_disables_their_own_account()
    {
        AssertFailed(await With(s => s.DisableAsync(_alice, _alice)), AccountErrors.OwnAccount);
    }

    [Fact]
    public async Task An_account_locked_by_wrong_passwords_shows_as_locked_and_can_be_unlocked()
    {
        await using (var scope = _services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<OosUser>>();
            var bob = await users.FindByIdAsync(_bob);
            await users.SetLockoutEndDateAsync(bob!, DateTimeOffset.UtcNow.AddMinutes(5));
        }

        var locked = await With(s => s.GetAsync(_bob));
        Assert.Equal(AccountStatus.Locked, locked!.Status);
        Assert.NotNull(locked.LockedUntil);

        AssertSucceeded(await With(s => s.EnableAsync(_alice, _bob)));
        Assert.False(await IsLockedOutAsync(_bob));
    }

    private async Task<bool> IsLockedOutAsync(string id)
    {
        await using var scope = _services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<OosUser>>();
        return await users.IsLockedOutAsync((await users.FindByIdAsync(id))!);
    }

    private async Task<IdentityResult> GrantToUserAsync(string id, string grant)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPermissionService>().GrantToUserAsync(id, grant);
    }

    /// <summary>Default roles kept in memory, in place of the bootstrap config file.</summary>
    private sealed class MemoryDefaultRoles : IDefaultRolesStore
    {
        private string[]? _ids;

        public IReadOnlyList<string>? Get() => _ids;

        public Task SetAsync(IReadOnlyList<string> roleIds)
        {
            _ids = roleIds.ToArray();
            return Task.CompletedTask;
        }
    }

    /// <summary>A catalog that declares just the given keys.</summary>
    private sealed class Catalog(params string[] keys) : IPermissionCatalog
    {
        public IReadOnlyList<PermissionDescriptor> Permissions { get; } =
            keys.Select(k => new PermissionDescriptor(k, k, k, [], typeof(Catalog))).ToList();

        public bool TryGet(string key, [NotNullWhen(true)] out PermissionDescriptor? descriptor)
        {
            descriptor = Permissions.FirstOrDefault(p => p.Key == key);
            return descriptor is not null;
        }
    }
}
