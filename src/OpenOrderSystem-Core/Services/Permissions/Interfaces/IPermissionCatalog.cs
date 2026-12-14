using System.Diagnostics.CodeAnalysis;
using OpenOrderSystem.Core.Services.__BuilderExtensions;

namespace OpenOrderSystem.Core.Services.Permissions.Interfaces;

/// <summary>
/// The declared permissions, built at startup by <see cref="PermissionBuilderExtensions.AddOosPermissions"/>.
/// The source of truth for which permissions exist.
/// </summary>
public interface IPermissionCatalog
{
    /// <summary>Every declared permission, ordered by key.</summary>
    IReadOnlyList<PermissionDescriptor> Permissions { get; }

    /// <summary>Looks up a permission by key.</summary>
    /// <param name="key">The permission key. Matched exactly, case-sensitive.</param>
    /// <param name="descriptor">The permission, when found.</param>
    /// <returns><see langword="true"/> if a permission with that key is declared.</returns>
    bool TryGet(string key, [NotNullWhen(true)] out PermissionDescriptor? descriptor);
}

/// <summary>
/// One declared permission, as given by its <see cref="PermissionAttribute"/>.
/// </summary>
/// <param name="Key">The permission key, such as <c>devices.enroll</c>.</param>
/// <param name="DisplayName">The name shown in the admin area. The key when the attribute gives none.</param>
/// <param name="Description">What the permission allows.</param>
/// <param name="DefaultRoles">The roles granted the permission the first time the key is seen.</param>
/// <param name="DeclaringType">The <see cref="IPermissionSet"/> class the key is declared on.</param>
public sealed record PermissionDescriptor(
    string Key,
    string DisplayName,
    string Description,
    IReadOnlyList<string> DefaultRoles,
    Type DeclaringType);
