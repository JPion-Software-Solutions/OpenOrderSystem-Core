using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenOrderSystem.Core.Bootstrapper;
using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Authorization;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;
using OpenOrderSystem.Core.Data.DataModels.V2.Auth;

namespace OpenOrderSystem.Core.Services.__BuilderExtensions;

/// <summary>
/// The permission service group: the permission catalog, permission and system admin policies, the
/// permission service, the guarded Identity managers and default-role seeding.
/// </summary>
public static class PermissionBuilderExtensions
{
    /// <summary>
    /// Registers the permission service group. Safe to call more than once.
    /// </summary>
    /// <remarks>
    /// <para>Registers:</para>
    /// <list type="bullet">
    /// <item>the singleton <see cref="IPermissionCatalog"/>, found by scanning every loaded assembly (see
    /// <see cref="AddPermissionCatalog"/>);</item>
    /// <item><see cref="OosPermissionPolicyProvider"/> as the <see cref="IAuthorizationPolicyProvider"/>,
    /// replacing the default, <see cref="PermissionAuthorizationHandler"/>,
    /// <see cref="AnyPermissionAuthorizationHandler"/> and <see cref="SystemAdminAuthorizationHandler"/>;</item>
    /// <item><see cref="OosUserManager"/> and <see cref="OosRoleManager"/> in place of
    /// <c>UserManager&lt;OosUser&gt;</c> and <c>RoleManager&lt;IdentityRole&gt;</c>, whether ASP.NET Identity
    /// is added before or after this call, to guard the <see cref="OosRoles.SystemAdmin"/> role;</item>
    /// <item>the scoped <see cref="IPermissionService"/> (<see cref="IdentityPermissionService"/>), which
    /// needs ASP.NET Identity (<c>UserManager&lt;OosUser&gt;</c>, <c>RoleManager&lt;IdentityRole&gt;</c>)
    /// and <c>OosDbContext</c> registered;</item>
    /// <item>a hosted service that logs the scan's warnings and gives newly declared permissions to their
    /// default roles at startup, recording the keys it has handled in <paramref name="bootConfig"/>.</item>
    /// </list>
    /// <para>
    /// Only assemblies already loaded into the app domain are scanned, so load plugin assemblies before
    /// calling this.
    /// </para>
    /// </remarks>
    /// <param name="bob">The web application builder.</param>
    /// <param name="bootConfig">The bootstrap config, where the default-role seeding keeps its record.</param>
    /// <exception cref="InvalidOperationException">
    /// Thrown if permission declarations are wrong. See <see cref="AddPermissionCatalog"/>.
    /// </exception>
    public static WebApplicationBuilder AddOosPermissions(this WebApplicationBuilder bob, Configuration bootConfig)
    {
        ArgumentNullException.ThrowIfNull(bob);
        ArgumentNullException.ThrowIfNull(bootConfig);

        if (bob.Services.Any(d => d.ServiceType == typeof(IPermissionCatalog))) return bob;

        AddPermissionCatalog(bob.Services);

        bob.Services.AddMemoryCache();
        bob.Services.AddAuthorization();
        bob.Services.Replace(ServiceDescriptor.Singleton<IAuthorizationPolicyProvider, OosPermissionPolicyProvider>());
        bob.Services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, PermissionAuthorizationHandler>());
        bob.Services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, SystemAdminAuthorizationHandler>());
        bob.Services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, AnyPermissionAuthorizationHandler>());
        bob.Services.TryAddScoped<IPermissionService, IdentityPermissionService>();
        bob.Services.AddHttpContextAccessor();
        bob.Services.TryAddScoped<CurrentUserPermissions>();

        // AddIdentity registers its managers with TryAdd, and Replace adds when nothing is there yet, so
        // these win in either order.
        bob.Services.Replace(ServiceDescriptor.Scoped<UserManager<OosUser>, OosUserManager>());
        bob.Services.Replace(ServiceDescriptor.Scoped<RoleManager<IdentityRole>, OosRoleManager>());

        bob.Services.AddHostedService(sp => new PermissionDefaultsSeeder(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<IPermissionCatalog>(),
            bootConfig,
            sp.GetRequiredService<ILogger<PermissionDefaultsSeeder>>()));

        return bob;
    }

    /// <summary>
    /// Scans every loaded assembly that can declare permissions and registers the singleton
    /// <see cref="IPermissionCatalog"/>.
    /// </summary>
    /// <remarks>
    /// Every field with <see cref="PermissionAttribute"/> on a type implementing <see cref="IPermissionSet"/>
    /// becomes a permission. Only this assembly and assemblies that reference it are scanned (see
    /// <see cref="AttributedTypeScanner.CandidateTypes"/>).
    /// <para>
    /// Two things are warnings, logged at startup, not errors: <see cref="OosRoles.SystemAdmin"/> in
    /// <see cref="PermissionAttribute.DefaultRoles"/> (dropped, since system admins hold every permission
    /// anyway), and a <see cref="RequiresPermissionAttribute"/> naming an undeclared key (likely a removed
    /// plugin's; the endpoint then denies everyone).
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown, listing every problem, if an assembly's types cannot be loaded, a <c>[Permission]</c> field is
    /// not a <c>const string</c> or is on a type that doesn't implement <see cref="IPermissionSet"/>, a key is
    /// malformed (see <see cref="PermissionGrants.IsValidKey"/>) or declared more than once, or a default
    /// role name is blank. Nothing is registered when this is thrown.
    /// </exception>
    private static void AddPermissionCatalog(IServiceCollection services)
    {
        const BindingFlags fieldFlags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var errors = new List<string>();
        var warnings = new List<string>();
        var found = new List<(PermissionDescriptor Descriptor, string Field)>();
        var required = new List<(string Key, string Where)>();

        foreach (var type in AttributedTypeScanner.CandidateTypes(typeof(IPermissionSet).Assembly, errors))
        {
            CollectRequiredPermissions(type, required);

            foreach (var field in type.GetFields(fieldFlags))
            {
                if (field.GetCustomAttribute<PermissionAttribute>(inherit: false) is not { } attribute) continue;

                var name = $"{type.FullName}.{field.Name} ({type.Assembly.GetName().Name})";

                if (!typeof(IPermissionSet).IsAssignableFrom(type))
                {
                    errors.Add($"{name} has [Permission] but {type.Name} does not implement {nameof(IPermissionSet)}.");
                    continue;
                }

                if (!field.IsLiteral || field.FieldType != typeof(string) || field.GetRawConstantValue() is not string key)
                {
                    errors.Add($"{name} has [Permission] but is not a const string with a value.");
                    continue;
                }

                if (!PermissionGrants.IsValidKey(key))
                    errors.Add($"{name} has [Permission] with key \"{key}\", which is not a valid permission key " +
                               "(two or more dot-separated segments of lowercase letters, digits and underscores, each starting with a letter).");

                var roles = attribute.DefaultRoles ?? [];
                if (roles.Any(string.IsNullOrWhiteSpace))
                    errors.Add($"{name} has [Permission] with a null, empty or whitespace default role.");

                if (roles.Any(OosRoles.IsSystemAdmin))
                {
                    warnings.Add($"{name} lists {OosRoles.SystemAdmin} in DefaultRoles. System admins hold every permission " +
                                 "already, so it was ignored; no editable role gets this permission by default.");
                    roles = roles.Where(r => !OosRoles.IsSystemAdmin(r)).ToArray();
                }

                found.Add((new PermissionDescriptor(
                    key,
                    string.IsNullOrWhiteSpace(attribute.DisplayName) ? key : attribute.DisplayName,
                    attribute.Description ?? string.Empty,
                    roles.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    type), name));
            }
        }

        foreach (var group in found.GroupBy(f => f.Descriptor.Key, StringComparer.Ordinal).Where(g => g.Count() > 1))
            errors.Add($"Permission key \"{group.Key}\" is declared more than once: {string.Join(", ", group.Select(f => f.Field))}.");

        AttributedTypeScanner.ThrowIfAny(errors, "Permission registration failed:");

        var declared = found.Select(f => f.Descriptor.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, where) in required.Where(r => !declared.Contains(r.Key)))
            warnings.Add($"{where} has [RequiresPermission(\"{key}\")], which is not a declared permission. " +
                         "Everyone is denied it. If a plugin that declared it was removed, clean up its leftovers.");

        services.AddSingleton<IPermissionCatalog>(new PermissionCatalog(found.Select(f => f.Descriptor), warnings));
    }

    /// <summary>Adds every <see cref="RequiresPermissionAttribute"/> on a type and its own methods to <paramref name="required"/>.</summary>
    private static void CollectRequiredPermissions(Type type, List<(string Key, string Where)> required)
    {
        const BindingFlags methodFlags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (var attribute in type.GetCustomAttributes<RequiresPermissionAttribute>(inherit: false))
            required.Add((attribute.Permission, AttributedTypeScanner.Describe(type)));
        foreach (var attribute in type.GetCustomAttributes<RequiresAnyPermissionAttribute>(inherit: false))
        foreach (var key in attribute.Permissions)
            required.Add((key, AttributedTypeScanner.Describe(type)));

        foreach (var method in type.GetMethods(methodFlags))
        {
            var where = $"{type.FullName}.{method.Name} ({type.Assembly.GetName().Name})";
            foreach (var attribute in method.GetCustomAttributes<RequiresPermissionAttribute>(inherit: false))
                required.Add((attribute.Permission, where));
            foreach (var attribute in method.GetCustomAttributes<RequiresAnyPermissionAttribute>(inherit: false))
            foreach (var key in attribute.Permissions)
                required.Add((key, where));
        }
    }
}
