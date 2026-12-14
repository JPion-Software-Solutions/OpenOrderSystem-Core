using OpenOrderSystem.Core.Services.Permissions.Interfaces;
using OpenOrderSystem.Core.Services.__BuilderExtensions;

namespace OpenOrderSystem.Core.Services.Permissions;

/// <summary>
/// Declares a permission. Goes on a <c>const string</c> field of a class implementing
/// <see cref="IPermissionSet"/>; the field's value is the permission key.
/// </summary>
/// <remarks>
/// <para>
/// This is the only place a permission is declared.
/// <see cref="PermissionBuilderExtensions.AddOosPermissions"/> finds every such field at startup and adds
/// it to the <see cref="IPermissionCatalog"/>.
/// </para>
/// <para>
/// A key is two or more dot-separated segments of lowercase letters, digits and underscores, each starting
/// with a letter, such as <c>devices.enroll</c> or <c>orders.queue.advance</c>. Keys must be unique across
/// all assemblies. Startup fails, listing every problem, if a key is malformed or shared, or if the
/// attribute is on anything other than a <c>const string</c> field of an <see cref="IPermissionSet"/>.
/// </para>
/// </remarks>
/// <param name="displayName">The name shown in the admin area. Falls back to the key when blank.</param>
/// <param name="description">What the permission allows, for help text in the admin area.</param>
[AttributeUsage(AttributeTargets.Field, Inherited = false, AllowMultiple = false)]
public sealed class PermissionAttribute(string displayName, string description) : Attribute
{
    /// <summary>The name shown in the admin area.</summary>
    public string DisplayName { get; } = displayName;

    /// <summary>What the permission allows, for help text in the admin area.</summary>
    public string Description { get; } = description;

    /// <summary>
    /// Names of the roles that get this permission the first time this install sees the key. Matched
    /// against role names the way Identity matches them (normalized, so case doesn't matter).
    /// </summary>
    /// <remarks>
    /// Granted once only. Later changes to this list, and roles created or renamed later, have no
    /// effect, and a permission an admin revokes is never granted again. A role that doesn't exist when
    /// the key is first seen is skipped; the permission then has to be granted by hand.
    /// </remarks>
    public string[] DefaultRoles { get; set; } = [];
}
