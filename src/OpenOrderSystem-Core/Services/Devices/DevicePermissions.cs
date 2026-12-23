using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Services.Devices;

/// <summary>Permissions for managing devices.</summary>
public sealed class DevicePermissions : IPermissionSet
{
    /// <summary>
    /// Approve a browser or machine as a device. Checked when a device is enrolled, including password
    /// approval at the device, which signs no one in.
    /// </summary>
    [Permission("Enroll devices",
        "Approve a browser or machine as a device, such as a staff order terminal, and create devices while doing so.",
        DefaultRoles = ["admin"])]
    public const string Enroll = "devices.enroll";

    /// <summary>Change and remove the devices that are already enrolled, from the dashboard's devices pages.</summary>
    [Permission("Manage devices",
        "Rename, disable and remove enrolled devices, such as staff order terminals, printers and print bridges, " +
        "and change their settings.",
        DefaultRoles = ["admin"])]
    public const string Manage = "devices.manage";
}
