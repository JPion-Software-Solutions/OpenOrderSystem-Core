// OpenOrderSystem.Core/Ui/Staff/Dashboard/OosSys/OosSysController.cs

using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Authorization;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.OosSys;

/// <summary>
/// The dashboard's system pages: how the system itself runs.
/// Placeholders for now: each page says it isn't ready yet.
/// </summary>
[OosUiActiveMode("run_oos")]
public class OosSysController : Controller
{
    /// <summary>The email page: delivery settings and templates. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(SystemPermissions.ManageSystem)]
    public IActionResult Email() => View();

    /// <summary>The SMS page: text message delivery. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(SystemPermissions.ManageSystem)]
    public IActionResult Sms() => View();

    /// <summary>The keyring page: stored secrets. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(SystemPermissions.ManageSystem)]
    public IActionResult Keyring() => View();

    /// <summary>The logs page. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(SystemPermissions.ManageSystem)]
    public IActionResult Logs() => View();

    /// <summary>The plugins page. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(SystemPermissions.ManageSystem)]
    public IActionResult Plugins() => View();

    /// <summary>The backups page. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(SystemPermissions.ManageSystem)]
    public IActionResult Backups() => View();
}
