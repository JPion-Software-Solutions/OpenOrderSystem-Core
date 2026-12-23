using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Makes every declared permission key usable as a policy name, so
/// <c>[Authorize(Policy = DevicePermissions.Enroll)]</c> (or <see cref="RequiresPermissionAttribute"/>) works
/// without registering a policy per permission. Also provides <see cref="PermissionPolicies.AnyOf"/> policies (any one
/// of several permissions) and the <see cref="RequiresSystemAdminAttribute.PolicyName"/> policy.
/// </summary>
/// <remarks>
/// <para>
/// A permission policy authenticates with the Identity cookie
/// (<see cref="IdentityConstants.ApplicationScheme"/>) only, requires a signed-in user, and adds a
/// <see cref="PermissionRequirement"/>. Because the scheme is fixed, a device credential or any other
/// scheme can never satisfy one. The system admin policy works the same way with a
/// <see cref="SystemAdminRequirement"/>.
/// </para>
/// <para>
/// Any other name goes to the default provider, so policies registered through
/// <see cref="AuthorizationOptions"/> keep working. A name shaped like a permission key that isn't declared
/// (a plugin that was removed, say) gets a policy that denies everyone, and a warning is logged once; the
/// app keeps running. Any other unknown name throws, so a typo in an ordinary policy name is noticed.
/// </para>
/// </remarks>
public sealed class OosPermissionPolicyProvider(
    IPermissionCatalog catalog,
    IOptions<AuthorizationOptions> options,
    ILogger<OosPermissionPolicyProvider> logger)
    : IAuthorizationPolicyProvider
{
    private readonly DefaultAuthorizationPolicyProvider _fallback = new(options);
    private readonly ConcurrentDictionary<string, AuthorizationPolicy> _policies = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, AuthorizationPolicy> _undeclared = new(StringComparer.Ordinal);

    private static readonly AuthorizationPolicy SystemAdminPolicy = IdentityOnly()
        .AddRequirements(new SystemAdminRequirement())
        .Build();

    /// <inheritdoc />
    public async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (catalog.TryGet(policyName, out _))
            return _policies.GetOrAdd(policyName, BuildPermissionPolicy);

        if (policyName == RequiresSystemAdminAttribute.PolicyName)
            return SystemAdminPolicy;

        if (PermissionPolicies.ParseAnyOf(policyName) is { } anyOf)
            return _policies.GetOrAdd(policyName, _ => BuildAnyOfPolicy(policyName, anyOf));

        if (await _fallback.GetPolicyAsync(policyName) is { } registered)
            return registered;

        if (PermissionGrants.IsValidKey(policyName))
            return _undeclared.GetOrAdd(policyName, BuildDenyPolicy);

        throw new InvalidOperationException(
            $"No authorization policy named \"{policyName}\". It is not a declared permission " +
            "(see IPermissionCatalog) and no policy with that name is registered.");
    }

    /// <inheritdoc />
    public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _fallback.GetDefaultPolicyAsync();

    /// <inheritdoc />
    public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => _fallback.GetFallbackPolicyAsync();

    private static AuthorizationPolicyBuilder IdentityOnly() => new AuthorizationPolicyBuilder()
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireAuthenticatedUser();

    private static AuthorizationPolicy BuildPermissionPolicy(string permission) => IdentityOnly()
        .AddRequirements(new PermissionRequirement(permission))
        .Build();

    /// <summary>
    /// A policy met by any of the declared keys. Undeclared keys are left out with a warning; with none declared,
    /// everyone is denied.
    /// </summary>
    private AuthorizationPolicy BuildAnyOfPolicy(string policyName, string[] keys)
    {
        var declared = keys.Where(k => catalog.TryGet(k, out _)).ToArray();
        foreach (var key in keys.Except(declared, StringComparer.Ordinal))
            logger.LogWarning(
                "Permission {Permission} in policy {Policy} is not declared (was its plugin removed?). It never matches.",
                key, policyName);

        return declared.Length == 0
            ? IdentityOnly().RequireAssertion(_ => false).Build()
            : IdentityOnly().AddRequirements(new AnyPermissionRequirement(declared)).Build();
    }

    private AuthorizationPolicy BuildDenyPolicy(string key)
    {
        logger.LogWarning(
            "Permission {Permission} is required by an endpoint but is not declared (was its plugin removed?). Everyone is denied.",
            key);
        return IdentityOnly().RequireAssertion(_ => false).Build();
    }
}
