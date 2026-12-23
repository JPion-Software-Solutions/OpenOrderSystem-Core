using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Authorization;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Tests.Services.Permissions;

/// <summary>
/// <see cref="PermissionPolicies.AnyOf"/> policies end to end: the name, <see cref="OosPermissionPolicyProvider"/>
/// and <see cref="AnyPermissionAuthorizationHandler"/>, through ASP.NET's authorization service.
/// </summary>
public sealed class AnyPermissionPolicyTests
{
    private const string Orders = "orders.manage", Catalog = "catalog.manage", Devices = "devices.manage";

    private static IAuthorizationService Authorization(params string[] held)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorizationCore();
        services.AddSingleton<IPermissionCatalog>(new FakeCatalog(Orders, Catalog, Devices));
        services.AddSingleton<IPermissionService>(new FakePermissions(held));
        services.AddSingleton<IAuthorizationPolicyProvider, OosPermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, AnyPermissionAuthorizationHandler>();
        return services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();
    }

    private static readonly ClaimsPrincipal SignedIn =
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "u1")], IdentityConstants.ApplicationScheme));

    private static async Task<bool> AllowedAsync(IAuthorizationService authorization, string policy) =>
        (await authorization.AuthorizeAsync(SignedIn, policy)).Succeeded;

    [Fact]
    public void The_name_is_the_same_in_any_order_and_without_repeats()
    {
        Assert.Equal(PermissionPolicies.AnyOf(Orders, Catalog), PermissionPolicies.AnyOf(Catalog, Orders, Catalog));
        Assert.NotEqual(PermissionPolicies.AnyOf(Orders), PermissionPolicies.AnyOf(Orders, Catalog));
    }

    [Fact]
    public void An_empty_set_is_refused()
    {
        Assert.Throws<ArgumentException>(() => PermissionPolicies.AnyOf());
    }

    [Fact]
    public void The_attribute_uses_the_any_of_policy()
    {
        Assert.Equal(PermissionPolicies.AnyOf(Orders, Catalog), new RequiresAnyPermissionAttribute(Catalog, Orders).Policy);
    }

    [Fact]
    public async Task Holding_any_one_of_the_permissions_is_enough()
    {
        var policy = PermissionPolicies.AnyOf(Orders, Catalog);

        Assert.True(await AllowedAsync(Authorization(Catalog), policy));
        Assert.True(await AllowedAsync(Authorization(Orders, Catalog), policy));
        Assert.False(await AllowedAsync(Authorization(Devices), policy));
        Assert.False(await AllowedAsync(Authorization(), policy));
    }

    [Fact]
    public async Task Undeclared_keys_never_match_and_none_declared_denies_everyone()
    {
        Assert.True(await AllowedAsync(Authorization(Orders), PermissionPolicies.AnyOf(Orders, "gone.away")));
        Assert.False(await AllowedAsync(Authorization("gone.away"), PermissionPolicies.AnyOf(Orders, "gone.away")));
        Assert.False(await AllowedAsync(Authorization("gone.away"), PermissionPolicies.AnyOf("gone.away")));
    }

    [Fact]
    public async Task The_policy_needs_a_signed_in_user_and_the_identity_cookie()
    {
        var provider = new OosPermissionPolicyProvider(new FakeCatalog(Orders),
            Microsoft.Extensions.Options.Options.Create(new AuthorizationOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<OosPermissionPolicyProvider>.Instance);

        var policy = await provider.GetPolicyAsync(PermissionPolicies.AnyOf(Orders));

        Assert.Equal([IdentityConstants.ApplicationScheme], policy!.AuthenticationSchemes);
        Assert.Contains(policy.Requirements, r => r is DenyAnonymousAuthorizationRequirement);
        Assert.Contains(policy.Requirements, r => r is AnyPermissionRequirement { Permissions: [Orders] });
    }

    /// <summary>A catalog that declares just the given keys.</summary>
    private sealed class FakeCatalog(params string[] keys) : IPermissionCatalog
    {
        public IReadOnlyList<PermissionDescriptor> Permissions { get; } =
            keys.Select(k => new PermissionDescriptor(k, k, k, [], typeof(FakeCatalog))).ToList();

        public bool TryGet(string key, [NotNullWhen(true)] out PermissionDescriptor? descriptor)
        {
            descriptor = Permissions.FirstOrDefault(p => p.Key == key);
            return descriptor is not null;
        }
    }

    /// <summary>A permission service where every user holds exactly the given keys. Only the checks are used.</summary>
    private sealed class FakePermissions(params string[] held) : IPermissionService
    {
        public Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permission) =>
            Task.FromResult(held.Contains(permission));

        public Task<bool> HasPermissionAsync(string userId, string permission) =>
            Task.FromResult(held.Contains(permission));

        public Task<bool> IsSystemAdminAsync(ClaimsPrincipal user) => Task.FromResult(false);
        public Task<bool> IsSystemAdminAsync(string userId) => Task.FromResult(false);

        public Task<IReadOnlySet<string>> GetPermissionsAsync(ClaimsPrincipal user) =>
            Task.FromResult<IReadOnlySet<string>>(held.ToHashSet());

        public Task<IReadOnlySet<string>> GetPermissionsAsync(string userId) =>
            Task.FromResult<IReadOnlySet<string>>(held.ToHashSet());

        public Task<IReadOnlyList<string>?> GetRoleGrantsAsync(string roleName) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>?> GetUserGrantsAsync(string userId) => throw new NotSupportedException();
        public Task<IdentityResult> GrantToRoleAsync(string roleName, string grant) => throw new NotSupportedException();
        public Task<IdentityResult> RevokeFromRoleAsync(string roleName, string grant) => throw new NotSupportedException();
        public Task<IdentityResult> GrantToUserAsync(string userId, string grant) => throw new NotSupportedException();
        public Task<IdentityResult> RevokeFromUserAsync(string userId, string grant) => throw new NotSupportedException();
        public Task<IdentityResult> AddUserToRoleAsync(string userId, string roleName) => throw new NotSupportedException();
        public Task<IdentityResult> RemoveUserFromRoleAsync(string userId, string roleName) => throw new NotSupportedException();
    }
}
