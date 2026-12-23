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
/// <see cref="RoleService"/> with real Identity on a migrated SQLite database. The cast:
/// <list type="bullet">
/// <item>root: system admin;</item>
/// <item>alice: admin, every permission in the test catalog;</item>
/// <item>bob: manager, can manage roles, plus orders and the terminal;</item>
/// <item>dave: staff, the terminal only.</item>
/// </list>
/// </summary>
public sealed class RoleServiceTests : IAsyncLifetime
{
    private const string Password = "secret-123";

    private static readonly string[] Declared =
    [
        UserPermissions.ManageRoles, UserPermissions.GrantAccess, OrderingPermissions.ManageOrders,
        OrderingPermissions.ManageStages, CatalogPermissions.ManageCatalog, TerminalPermissions.ViewOrderTerminal,
    ];

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private ServiceProvider _services = null!;
    private string _root = null!, _alice = null!, _bob = null!, _dave = null!;

    public async Task InitializeAsync()
    {
        _connection.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddDataProtection();
        services.AddDbContext<SqliteOosDbContext>(o => o.UseSqlite(_connection));
        services.AddScoped<OosDbContext>(sp => sp.GetRequiredService<SqliteOosDbContext>());
        services.AddIdentityCore<OosUser>(o =>
            {
                o.Password.RequireUppercase = false;
                o.Password.RequireLowercase = false;
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<OosDbContext>();
        services.Replace(ServiceDescriptor.Scoped<UserManager<OosUser>, OosUserManager>());
        services.Replace(ServiceDescriptor.Scoped<RoleManager<IdentityRole>, OosRoleManager>());
        services.AddSingleton<IPermissionCatalog>(new Catalog(Declared));
        services.AddSingleton<IDefaultRolesStore, MemoryDefaultRoles>();
        services.AddScoped<IPermissionService, IdentityPermissionService>();
        services.AddScoped<IRoleService, RoleService>();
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
        foreach (var key in new[] { UserPermissions.ManageRoles, OrderingPermissions.ManageOrders, TerminalPermissions.ViewOrderTerminal })
            await GrantAsync(permissions.GrantToRoleAsync(OosRoles.Manager, key));
        await GrantAsync(permissions.GrantToRoleAsync(OosRoles.Staff, TerminalPermissions.ViewOrderTerminal));

        var users = sp.GetRequiredService<UserManager<OosUser>>();
        _root = await AddUserAsync(users, "root", OosRoles.SystemAdmin);
        _alice = await AddUserAsync(users, "alice", OosRoles.Admin);
        _bob = await AddUserAsync(users, "bob", OosRoles.Manager);
        _dave = await AddUserAsync(users, "dave", OosRoles.Staff);
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        _connection.Dispose();
    }

    private static async Task GrantAsync(Task<IdentityResult> grant) => Assert.True((await grant).Succeeded);

    private static async Task<string> AddUserAsync(UserManager<OosUser> users, string name, string role)
    {
        var user = new OosUser { UserName = name };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user.Id;
    }

    private async Task<T> With<T>(Func<IRoleService, Task<T>> act)
    {
        await using var scope = _services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<IRoleService>());
    }

    private async Task<T> WithAccounts<T>(Func<IUserAccountService, Task<T>> act)
    {
        await using var scope = _services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<IUserAccountService>());
    }

    private async Task<IReadOnlySet<string>> PermissionsOfAsync(string id)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPermissionService>().GetPermissionsAsync(id);
    }

    private async Task<UserRole?> RoleAsync(string name) => (await With(s => s.ListAsync())).FirstOrDefault(r => r.Name == name);

    private async Task<string> IdOfAsync(string name) => (await RoleAsync(name))!.Id;

    private static void AssertFailed(IdentityResult result, string code) =>
        Assert.Contains(result.Errors, e => e.Code == code);

    private static void AssertSucceeded(IdentityResult result) =>
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Description}")));

    // ---- listing and access --------------------------------------------------------------------------------------

    [Fact]
    public async Task Roles_are_listed_with_their_permissions_and_member_counts()
    {
        var roles = await With(s => s.ListAsync());

        Assert.Equal([OosRoles.Admin, OosRoles.Manager, OosRoles.Staff, OosRoles.SystemAdmin], roles.Select(r => r.Name));
        var staff = roles.Single(r => r.Name == OosRoles.Staff);
        Assert.Equal([TerminalPermissions.ViewOrderTerminal], staff.Grants);
        Assert.Equal(1, staff.MemberCount);
        Assert.True(roles.Single(r => r.Name == OosRoles.SystemAdmin).IsSystemAdmin);
    }

    [Fact]
    public async Task Access_lists_the_roles_below_the_user_and_never_system_admin()
    {
        var bob = await With(s => s.GetAccessAsync(_bob));
        var root = await With(s => s.GetAccessAsync(_root));
        var dave = await With(s => s.GetAccessAsync(_dave));

        Assert.True(bob.CanManage);
        Assert.Equal(new HashSet<string> { await IdOfAsync(OosRoles.Manager), await IdOfAsync(OosRoles.Staff) },
            bob.ReachableRoles);
        Assert.Equal(3, bob.GrantablePermissions.Count);
        Assert.DoesNotContain(OosRoles.SystemAdminId, root.ReachableRoles);
        Assert.False(dave.CanManage);
        Assert.Empty(dave.ReachableRoles);
    }

    // ---- adding --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_role_is_added_under_its_stored_name_with_its_permissions()
    {
        AssertSucceeded(await With(s => s.CreateAsync(_bob, new NewUserRole("  Shift Lead ", [OrderingPermissions.ManageOrders]))));

        var role = await RoleAsync("shift_lead");
        Assert.Equal([OrderingPermissions.ManageOrders], role!.Grants);
        Assert.Equal(0, role.MemberCount);
    }

    [Fact]
    public async Task Adding_needs_manage_roles()
    {
        AssertFailed(await With(s => s.CreateAsync(_dave, new NewUserRole("Crew", []))), AccountErrors.NotAllowed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("!!")]
    [InlineData("9 lives")]
    [InlineData("café")]
    public async Task A_name_that_cant_be_stored_is_refused(string name)
    {
        AssertFailed(await With(s => s.CreateAsync(_alice, new NewUserRole(name, []))), AccountErrors.InvalidRoleName);
    }

    [Fact]
    public async Task A_taken_name_is_refused_however_it_is_typed()
    {
        AssertFailed(await With(s => s.CreateAsync(_alice, new NewUserRole("Manager", []))), "DuplicateRoleName");
        AssertFailed(await With(s => s.CreateAsync(_root, new NewUserRole("System Admin", []))), "DuplicateRoleName");
    }

    [Fact]
    public async Task Nobody_puts_a_permission_they_lack_into_a_role_and_nothing_is_saved()
    {
        AssertFailed(await With(s => s.CreateAsync(_bob, new NewUserRole("Buyer", [CatalogPermissions.ManageCatalog]))),
            AccountErrors.GrantOutOfReach);

        Assert.Null(await RoleAsync("buyer"));
    }

    [Fact]
    public async Task Only_a_system_admin_puts_a_wildcard_into_a_role()
    {
        AssertFailed(await With(s => s.CreateAsync(_alice, new NewUserRole("Floor", ["orders.*"]))),
            AccountErrors.GrantOutOfReach);
        AssertSucceeded(await With(s => s.CreateAsync(_root, new NewUserRole("Floor", ["orders.*"]))));
    }

    // ---- changing ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_role_is_renamed_and_its_permissions_changed_for_every_member()
    {
        var id = await IdOfAsync(OosRoles.Staff);

        AssertSucceeded(await With(s => s.UpdateAsync(_bob, id,
            new UserRoleChanges("Crew", [TerminalPermissions.ViewOrderTerminal, OrderingPermissions.ManageOrders]))));

        var crew = await RoleAsync("crew");
        Assert.Equal(id, crew!.Id);
        Assert.Equal(1, crew.MemberCount);
        Assert.Contains(OrderingPermissions.ManageOrders, await PermissionsOfAsync(_dave));
    }

    [Fact]
    public async Task Taking_a_permission_out_applies_to_members_at_once()
    {
        Assert.Contains(TerminalPermissions.ViewOrderTerminal, await PermissionsOfAsync(_dave));

        AssertSucceeded(await With(async s => await s.UpdateAsync(_bob, await IdOfAsync(OosRoles.Staff), new UserRoleChanges(Grants: []))));

        Assert.DoesNotContain(TerminalPermissions.ViewOrderTerminal, await PermissionsOfAsync(_dave));
    }

    [Fact]
    public async Task Nobody_changes_a_role_with_permissions_they_lack()
    {
        var admin = await IdOfAsync(OosRoles.Admin);

        AssertFailed(await With(s => s.UpdateAsync(_bob, admin, new UserRoleChanges(Grants: []))), AccountErrors.RoleOutOfReach);
        AssertFailed(await With(s => s.DeleteAsync(_bob, admin)), AccountErrors.RoleOutOfReach);
        Assert.Equal(Declared.Length, (await RoleAsync(OosRoles.Admin))!.Grants.Count);
    }

    [Fact]
    public async Task The_system_admin_role_cant_be_changed_or_deleted()
    {
        AssertFailed(await With(s => s.UpdateAsync(_root, OosRoles.SystemAdminId, new UserRoleChanges("Boss"))),
            OosRoleManager.ProtectedRoleCode);
        AssertFailed(await With(s => s.DeleteAsync(_root, OosRoles.SystemAdminId)), OosRoleManager.ProtectedRoleCode);
    }

    [Fact]
    public async Task A_wildcard_already_in_a_role_stays_when_someone_else_edits_it()
    {
        AssertSucceeded(await With(s => s.CreateAsync(_root, new NewUserRole("Floor", ["orders.*"]))));
        var floor = await IdOfAsync("floor");

        AssertSucceeded(await With(s => s.UpdateAsync(_alice, floor,
            new UserRoleChanges(Grants: ["orders.*", TerminalPermissions.ViewOrderTerminal]))));

        Assert.Equal(["orders.*", TerminalPermissions.ViewOrderTerminal], (await RoleAsync("floor"))!.Grants);
    }

    [Fact]
    public async Task Renaming_to_a_taken_name_changes_nothing()
    {
        var staff = await IdOfAsync(OosRoles.Staff);

        AssertFailed(await With(s => s.UpdateAsync(_bob, staff, new UserRoleChanges("Manager", []))), "DuplicateRoleName");

        Assert.Equal([TerminalPermissions.ViewOrderTerminal], (await RoleAsync(OosRoles.Staff))!.Grants);
    }

    [Fact]
    public async Task A_permission_that_no_longer_exists_can_stay_or_be_taken_out()
    {
        // A leftover from a retired permission: the permission service won't grant an undeclared key, so the row
        // is added the way it was left behind.
        await using (var scope = _services.CreateAsyncScope())
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            await GrantAsync(roles.AddClaimAsync((await roles.FindByNameAsync(OosRoles.Staff))!,
                new System.Security.Claims.Claim(PermissionGrants.ClaimType, "customers.manage")));
        }
        var staff = await IdOfAsync(OosRoles.Staff);

        AssertSucceeded(await With(s => s.UpdateAsync(_bob, staff,
            new UserRoleChanges(Grants: ["customers.manage", TerminalPermissions.ViewOrderTerminal]))));
        Assert.Contains("customers.manage", (await RoleAsync(OosRoles.Staff))!.Grants);

        AssertSucceeded(await With(s => s.UpdateAsync(_bob, staff,
            new UserRoleChanges(Grants: [TerminalPermissions.ViewOrderTerminal]))));
        Assert.Equal([TerminalPermissions.ViewOrderTerminal], (await RoleAsync(OosRoles.Staff))!.Grants);
    }

    // ---- deleting ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Deleting_a_role_takes_its_permissions_from_members_at_once_and_keeps_their_accounts()
    {
        Assert.Contains(TerminalPermissions.ViewOrderTerminal, await PermissionsOfAsync(_dave));

        AssertSucceeded(await With(async s => await s.DeleteAsync(_bob, await IdOfAsync(OosRoles.Staff))));

        Assert.Null(await RoleAsync(OosRoles.Staff));
        Assert.Empty(await PermissionsOfAsync(_dave));
        Assert.NotNull(await WithAccounts(s => s.GetAsync(_dave)));
    }

    // ---- default roles -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_default_role_above_the_user_can_stay_but_they_cant_add_one()
    {
        AssertSucceeded(await WithAccounts(s => s.SetDefaultRolesAsync(_alice, [OosRoles.Admin, OosRoles.Staff])));

        AssertSucceeded(await WithAccounts(s => s.SetDefaultRolesAsync(_bob, [OosRoles.Admin])));
        AssertSucceeded(await WithAccounts(s => s.SetDefaultRolesAsync(_bob, [OosRoles.Admin, OosRoles.Manager])));
        AssertSucceeded(await WithAccounts(s => s.SetDefaultRolesAsync(_bob, [])));
        AssertFailed(await WithAccounts(s => s.SetDefaultRolesAsync(_bob, [OosRoles.Admin])), AccountErrors.RoleOutOfReach);
        Assert.Empty(await WithAccounts(s => s.GetDefaultRolesAsync()));
    }

    // ---- names ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Shift lead", "shift_lead")]
    [InlineData("  Front-of-house  ", "front_of_house")]
    [InlineData("system_admin", "system_admin")]
    [InlineData("Team 2", "team_2")]
    [InlineData("a  -  b", "a_b")]
    public void Typed_names_are_stored_as_lowercase_words(string typed, string stored)
    {
        Assert.Equal(stored, RoleNames.Normalize(typed));
    }

    [Fact]
    public void Stored_names_read_as_words()
    {
        Assert.Equal("Shift lead", RoleNames.Display("shift_lead"));
        Assert.Equal("System admin", RoleNames.Display(OosRoles.SystemAdmin));
    }

    // ---- fakes ---------------------------------------------------------------------------------------------------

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
