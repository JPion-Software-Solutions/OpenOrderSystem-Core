using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Authorization;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard;

[OosUiActiveMode("run_oos")]
[RequiresPermission(GeneralPermissions.ViewDashboard)]
public class DashboardController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}