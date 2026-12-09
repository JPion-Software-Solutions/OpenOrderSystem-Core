using Microsoft.AspNetCore.Authorization;

namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Requires the signed-in user to have one permission. Added to every permission policy by
/// <see cref="OosPermissionPolicyProvider"/> and checked by <see cref="PermissionAuthorizationHandler"/>.
/// </summary>
/// <param name="Permission">The declared permission key.</param>
public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;
