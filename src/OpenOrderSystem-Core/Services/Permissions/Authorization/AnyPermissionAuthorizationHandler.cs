using Microsoft.AspNetCore.Authorization;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Meets an <see cref="AnyPermissionRequirement"/> when <see cref="IPermissionService"/> says the user has any of
/// its permissions. Never fails a requirement outright, so other handlers can still meet it.
/// </summary>
public sealed class AnyPermissionAuthorizationHandler(IPermissionService permissions)
    : AuthorizationHandler<AnyPermissionRequirement>
{
    /// <inheritdoc />
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, AnyPermissionRequirement requirement)
    {
        foreach (var permission in requirement.Permissions)
        {
            if (!await permissions.HasPermissionAsync(context.User, permission)) continue;
            context.Succeed(requirement);
            return;
        }
    }
}
