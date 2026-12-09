using System.Diagnostics.CodeAnalysis;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;
using OpenOrderSystem.Core.Services.__BuilderExtensions;

namespace OpenOrderSystem.Core.Services.Permissions;

/// <summary>
/// The in-memory <see cref="IPermissionCatalog"/>, built once by
/// <see cref="PermissionBuilderExtensions.AddOosPermissions"/>. Read-only.
/// </summary>
internal sealed class PermissionCatalog : IPermissionCatalog
{
    private readonly Dictionary<string, PermissionDescriptor> _byKey;

    /// <summary>Creates the catalog. Keys must already be unique; registration checks that first.</summary>
    /// <param name="descriptors">The declared permissions.</param>
    /// <param name="scanWarnings">Problems the scan found that don't stop startup, logged when the app starts.</param>
    internal PermissionCatalog(IEnumerable<PermissionDescriptor> descriptors, IEnumerable<string>? scanWarnings = null)
    {
        _byKey = descriptors.ToDictionary(d => d.Key, StringComparer.Ordinal);
        Permissions = _byKey.Values.OrderBy(d => d.Key, StringComparer.Ordinal).ToArray();
        ScanWarnings = scanWarnings?.ToArray() ?? [];
    }

    /// <summary>
    /// Problems the startup scan found that don't stop startup, such as an undeclared key in
    /// <c>[RequiresPermission]</c>. <see cref="PermissionDefaultsSeeder"/> logs them when the app starts.
    /// </summary>
    internal IReadOnlyList<string> ScanWarnings { get; }

    /// <inheritdoc />
    public IReadOnlyList<PermissionDescriptor> Permissions { get; }

    /// <inheritdoc />
    public bool TryGet(string key, [NotNullWhen(true)] out PermissionDescriptor? descriptor) =>
        _byKey.TryGetValue(key, out descriptor);
}
