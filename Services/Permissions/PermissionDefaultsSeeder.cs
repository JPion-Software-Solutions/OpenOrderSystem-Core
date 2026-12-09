using Microsoft.AspNetCore.Identity;
using OpenOrderSystem.Core.Bootstrapper;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Permissions;

/// <summary>
/// Gives each newly declared permission to its <see cref="PermissionAttribute.DefaultRoles"/>, once per
/// install. Runs when the app starts, after the databases are migrated and the core roles exist. It first
/// logs the warnings from the permission scan (see <see cref="PermissionCatalog.ScanWarnings"/>).
/// </summary>
/// <remarks>
/// <para>
/// The keys already handled are kept in the bootstrap config under <see cref="SeenKeysConfigKey"/>, not in
/// the database or the config store: the config store is readable from outside, and this list is internal.
/// A key on that list is never granted by default again, so a permission an admin revoked stays revoked,
/// and keys stay on the list after their declaring plugin is removed.
/// </para>
/// <para>
/// A default role that doesn't exist is skipped with a warning and the key is still marked as seen; the
/// permission then has to be granted by hand. If a grant fails for any other reason the key is left unseen,
/// so the next start tries again. Nothing here stops startup.
/// </para>
/// </remarks>
internal sealed class PermissionDefaultsSeeder(
    IServiceScopeFactory scopeFactory,
    IPermissionCatalog catalog,
    Configuration bootConfig,
    ILogger<PermissionDefaultsSeeder> logger) : IHostedService
{
    /// <summary>The bootstrap config key holding the permission keys already seen (a string array).</summary>
    internal const string SeenKeysConfigKey = "PERMISSIONS:SEEN_KEYS";

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (catalog is PermissionCatalog { ScanWarnings: { Count: > 0 } warnings })
            foreach (var warning in warnings)
                logger.LogWarning("Permission scan: {Warning}", warning);

        var seen = new SortedSet<string>(bootConfig.GetConfig<string[]>(SeenKeysConfigKey) ?? [], StringComparer.Ordinal);
        var unseen = catalog.Permissions.Where(p => !seen.Contains(p.Key)).ToList();
        if (unseen.Count == 0) return;

        await using var scope = scopeFactory.CreateAsyncScope();
        var permissions = scope.ServiceProvider.GetRequiredService<IPermissionService>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        foreach (var permission in unseen)
        {
            var done = true;

            foreach (var roleName in permission.DefaultRoles)
            {
                try
                {
                    if (!await roleManager.RoleExistsAsync(roleName))
                    {
                        logger.LogWarning(
                            "Permission {Permission}: default role {Role} does not exist, so it was not granted. Grant the permission by hand.",
                            permission.Key, roleName);
                        continue;
                    }

                    var result = await permissions.GrantToRoleAsync(roleName, permission.Key);
                    if (result.Succeeded)
                    {
                        logger.LogInformation("Permission {Permission} granted to default role {Role}.", permission.Key, roleName);
                    }
                    else
                    {
                        done = false;
                        logger.LogError("Permission {Permission}: granting default role {Role} failed: {Errors}. Will retry on next start.",
                            permission.Key, roleName, string.Join("; ", result.Errors.Select(e => e.Description)));
                    }
                }
                catch (Exception ex)
                {
                    done = false;
                    logger.LogError(ex, "Permission {Permission}: granting default role {Role} failed. Will retry on next start.",
                        permission.Key, roleName);
                }
            }

            if (done) seen.Add(permission.Key);
        }

        try
        {
            bootConfig.SetConfig(SeenKeysConfigKey, seen.ToArray());
            await bootConfig.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            // The grants are already saved; next start finds them present and only re-records the keys.
            logger.LogError(ex, "Could not save the seen permission keys to the bootstrap config.");
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
