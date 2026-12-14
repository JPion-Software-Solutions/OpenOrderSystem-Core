using Microsoft.AspNetCore.Identity;
using OpenOrderSystem.Core.Bootstrapper;
using OpenOrderSystem.Core.Services.Permissions;

namespace OpenOrderSystem.Core.Extensions.AspNet;

public static class WebApplicationExtensions
{
    /// <summary>
    /// The bootstrap config key recording that <see cref="OosRoles.InitialRoles"/> were created, so they are
    /// never created again after an admin deletes or renames one.
    /// </summary>
    internal const string InitialRolesCreatedConfigKey = "PERMISSIONS:INITIAL_ROLES_CREATED";

    /// <summary>
    /// Makes sure the protected <see cref="OosRoles.SystemAdmin"/> role exists (every start), and creates
    /// <see cref="OosRoles.InitialRoles"/> the first time an install starts. Call after migrations.
    /// </summary>
    /// <remarks>
    /// The initial roles are ordinary, editable roles: once they've been created (recorded under
    /// <see cref="InitialRolesCreatedConfigKey"/> in the bootstrap config), a deleted or renamed one is not
    /// brought back. If a role named <see cref="OosRoles.SystemAdmin"/> exists without the fixed id
    /// <see cref="OosRoles.SystemAdminId"/>, the protected role can't be created; that is logged as an error
    /// and startup continues.
    /// </remarks>
    /// <param name="app">The built web application.</param>
    /// <param name="bootConfig">The bootstrap config.</param>
    public static async Task EnsureCoreUserRolesCreated(this WebApplication app, Configuration bootConfig)
    {
        using var scope = app.Services.CreateScope();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<WebApplication>>();

        if (await roleManager.FindByIdAsync(OosRoles.SystemAdminId) is null)
        {
            if (await roleManager.FindByNameAsync(OosRoles.SystemAdmin) is { } impostor)
            {
                logger.LogError(
                    "A role named {Role} exists with id {Id}, not the built-in id {BuiltInId}, so the protected system admin role could not be created. Rename or remove that role.",
                    OosRoles.SystemAdmin, impostor.Id, OosRoles.SystemAdminId);
            }
            else
            {
                var result = await roleManager.CreateAsync(new IdentityRole(OosRoles.SystemAdmin) { Id = OosRoles.SystemAdminId });
                if (result.Succeeded)
                    logger.LogInformation("Created the {Role} role.", OosRoles.SystemAdmin);
                else
                    logger.LogError("Could not create the {Role} role: {Errors}", OosRoles.SystemAdmin,
                        string.Join("; ", result.Errors.Select(e => e.Description)));
            }
        }

        if (bootConfig.GetConfig<bool>(InitialRolesCreatedConfigKey)) return;

        var added = new List<string>();
        var failed = false;
        foreach (var role in OosRoles.InitialRoles)
        {
            if (await roleManager.RoleExistsAsync(role)) continue;

            var result = await roleManager.CreateAsync(new IdentityRole(role));
            if (result.Succeeded)
            {
                added.Add(role);
            }
            else
            {
                failed = true;
                logger.LogError("Could not create the initial role {Role}: {Errors}. Will retry on next start.", role,
                    string.Join("; ", result.Errors.Select(e => e.Description)));
            }
        }

        if (added.Count > 0)
            logger.LogInformation("Initial roles created: {Roles}", string.Join(", ", added));

        if (failed) return;
        bootConfig.SetConfig(InitialRolesCreatedConfigKey, true);
        await bootConfig.SaveChangesAsync();
    }
}
