using Microsoft.AspNetCore.Authorization;

namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Requires the signed-in user to have a permission to reach a controller or action. The same as
/// <c>[Authorize(Policy = permission)]</c>; see <see cref="OosPermissionPolicyProvider"/>.
/// </summary>
/// <remarks>
/// Can be used more than once, and with attributes on the controller; the user needs every permission
/// named. An undeclared key is logged as a warning at startup, and everyone is denied the endpoint
/// (see <see cref="OosPermissionPolicyProvider"/>); the app keeps running, since the key may belong to a
/// plugin that was removed.
/// </remarks>
/// <example>
/// <code>
/// [RequiresPermission(DevicePermissions.Enroll)]
/// public IActionResult Enroll() { ... }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequiresPermissionAttribute : AuthorizeAttribute
{
    /// <param name="permission">A declared permission key, such as <c>DevicePermissions.Enroll</c>.</param>
    public RequiresPermissionAttribute(string permission) : base(permission)
    {
        Permission = permission;
    }

    /// <summary>The permission key required.</summary>
    public string Permission { get; }
}
