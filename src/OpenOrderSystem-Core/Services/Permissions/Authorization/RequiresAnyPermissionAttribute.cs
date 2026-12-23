using Microsoft.AspNetCore.Authorization;

namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Requires the signed-in user to have at least one of several permissions to reach a controller or action. The
/// same as <c>[Authorize(Policy = PermissionPolicies.AnyOf(...))]</c>. Use it for a page that shows different
/// actions to different permissions; each action still needs its own <see cref="RequiresPermissionAttribute"/>.
/// </summary>
/// <remarks>
/// Undeclared keys are logged as a warning at startup and never match; if none of the keys is declared, everyone
/// is denied (see <see cref="OosPermissionPolicyProvider"/>).
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequiresAnyPermissionAttribute : AuthorizeAttribute
{
    /// <param name="permissions">Declared permission keys, any one of which is enough.</param>
    public RequiresAnyPermissionAttribute(params string[] permissions) : base(PermissionPolicies.AnyOf(permissions))
    {
        Permissions = permissions;
    }

    /// <summary>The permission keys, any one of which is enough.</summary>
    public IReadOnlyList<string> Permissions { get; }
}
