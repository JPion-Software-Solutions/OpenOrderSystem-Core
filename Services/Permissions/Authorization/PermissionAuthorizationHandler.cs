using Microsoft.AspNetCore.Authorization;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Meets a <see cref="PermissionRequirement"/> when <see cref="IPermissionService"/> says the user has the
/// permission. Never fails a requirement outright, so other handlers can still meet it.
/// </summary>
public sealed class PermissionAuthorizationHandler(IPermissionService permissions)
    : AuthorizationHandler<PermissionRequirement>
{
    /// <inheritdoc />
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (await permissions.HasPermissionAsync(context.User, requirement.Permission))
            context.Succeed(requirement);
    }
}
