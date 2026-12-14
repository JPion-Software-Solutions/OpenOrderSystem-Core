using Microsoft.AspNetCore.Authorization;

namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Requires the signed-in user to be a member of <see cref="OosRoles.SystemAdmin"/>. Added to the
/// <see cref="RequiresSystemAdminAttribute.PolicyName"/> policy by <see cref="OosPermissionPolicyProvider"/>
/// and checked by <see cref="SystemAdminAuthorizationHandler"/>.
/// </summary>
public sealed class SystemAdminRequirement : IAuthorizationRequirement;
