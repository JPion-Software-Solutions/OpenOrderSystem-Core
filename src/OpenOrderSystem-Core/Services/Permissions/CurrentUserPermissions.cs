using System.Security.Claims;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Permissions;

/// <summary>
/// Permission checks for the user of the current request, so views can ask without passing the user along.
/// Injected into every view under <c>Ui/</c> as <c>UserPermissions</c>:
/// <code>@if (await UserPermissions.HasAsync(GeneralPermissions.ViewBusinessReports)) { ... }</code>
/// </summary>
/// <remarks>
/// A thin layer over <see cref="IPermissionService"/>, which does the work and the caching. Outside a request
/// there is no user, and every check is false.
/// </remarks>
public sealed class CurrentUserPermissions(IPermissionService permissions, IHttpContextAccessor httpContext)
{
    private ClaimsPrincipal? User => httpContext.HttpContext?.User;

    /// <summary>Whether the current user holds <paramref name="permission"/>.</summary>
    /// <param name="permission">A declared permission key, such as <c>GeneralPermissions.ViewDashboard</c>.</param>
    /// <exception cref="InvalidOperationException">Thrown if the permission is not declared.</exception>
    public Task<bool> HasAsync(string permission) =>
        User is { } user ? permissions.HasPermissionAsync(user, permission) : Task.FromResult(false);

    /// <summary>Whether the current user holds at least one of <paramref name="permissions"/>.</summary>
    /// <param name="permissions">Declared permission keys.</param>
    public async Task<bool> HasAnyAsync(params string[] permissions)
    {
        foreach (var permission in permissions)
            if (await HasAsync(permission)) return true;
        return false;
    }

    /// <summary>Whether the current user is a system admin.</summary>
    public Task<bool> IsSystemAdminAsync() =>
        User is { } user ? permissions.IsSystemAdminAsync(user) : Task.FromResult(false);
}
