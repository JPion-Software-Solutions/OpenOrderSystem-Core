using Microsoft.AspNetCore.Authorization;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Permissions.Authorization;

/// <summary>
/// Meets a <see cref="SystemAdminRequirement"/> when <see cref="IPermissionService"/> says the user is a
/// system admin. Never fails a requirement outright, so other handlers can still meet it.
/// </summary>
public sealed class SystemAdminAuthorizationHandler(IPermissionService permissions)
    : AuthorizationHandler<SystemAdminRequirement>
{
    /// <inheritdoc />
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, SystemAdminRequirement requirement)
    {
        if (await permissions.IsSystemAdminAsync(context.User))
            context.Succeed(requirement);
    }
}
