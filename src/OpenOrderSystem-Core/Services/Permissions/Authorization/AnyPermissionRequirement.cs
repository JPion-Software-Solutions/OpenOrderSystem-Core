using Microsoft.AspNetCore.Authorization;

namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Requires the signed-in user to have at least one of several permissions. Added to
/// <see cref="PermissionPolicies.AnyOf"/> policies by <see cref="OosPermissionPolicyProvider"/> and checked by
/// <see cref="AnyPermissionAuthorizationHandler"/>.
/// </summary>
/// <param name="Permissions">The declared permission keys, any one of which is enough.</param>
public sealed record AnyPermissionRequirement(IReadOnlyList<string> Permissions) : IAuthorizationRequirement;
