using Microsoft.AspNetCore.Authorization;

namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Requires the signed-in user to be a member of <see cref="OosRoles.SystemAdmin"/>. For the few things no
/// permission can grant, above all changing who is a system admin. The same as
/// <c>[Authorize(Policy = RequiresSystemAdminAttribute.PolicyName)]</c>.
/// </summary>
/// <remarks>
/// Like permission policies, it authenticates with the Identity cookie only and looks membership up live.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class RequiresSystemAdminAttribute() : AuthorizeAttribute(PolicyName)
{
    /// <summary>The policy name. Not a valid permission key, so it can never clash with one.</summary>
    public const string PolicyName = "oos:system-admin";
}
