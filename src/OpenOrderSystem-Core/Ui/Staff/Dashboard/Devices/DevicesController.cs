// OpenOrderSystem.Core/Ui/Staff/Dashboard/Devices/DevicesController.cs

using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Services.Devices;
using OpenOrderSystem.Core.Services.Permissions.Authorization;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Devices;

/// <summary>
/// The dashboard's device pages: the machines the store uses.
/// Placeholders for now: each page says it isn't ready yet.
/// </summary>
[OosUiActiveMode("run_oos")]
public class DevicesController : Controller
{
    /// <summary>The terminals page: enrolled staff terminals. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(DevicePermissions.Manage)]
    public IActionResult Terminals() => View();

    /// <summary>The printers page. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(DevicePermissions.Manage)]
    public IActionResult Printers() => View();

    /// <summary>The print bridges page: the bridge programs that reach the printers. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(DevicePermissions.Manage)]
    public IActionResult PrintBridges() => View();
}
