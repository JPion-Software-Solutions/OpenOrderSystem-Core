using OpenOrderSystem.Core.Services.__BuilderExtensions;

namespace OpenOrderSystem.Core.Services.Permissions.Interfaces;

/// <summary>
/// Marks a class that declares permissions. Each permission is a <c>const string</c> field on the class
/// carrying <see cref="PermissionAttribute"/>; the field's value is the permission key.
/// </summary>
/// <remarks>
/// <see cref="PermissionBuilderExtensions.AddOosPermissions"/> scans every loaded assembly that references
/// Core for these classes at startup and builds the <see cref="IPermissionCatalog"/>. A plugin declares
/// its permissions the same way. The interface has no members; it only keeps <c>[Permission]</c> fields
/// in classes meant to hold them.
/// </remarks>
/// <example>
/// <code>
/// public sealed class DevicePermissions : IPermissionSet
/// {
///     [Permission("Enroll devices", "Register a browser or machine as a device.", DefaultRoles = ["admin"])]
///     public const string Enroll = "devices.enroll";
/// }
/// </code>
/// </example>
public interface IPermissionSet;
