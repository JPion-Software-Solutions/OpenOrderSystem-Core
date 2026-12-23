// OpenOrderSystem.Core/Ui/Staff/Dashboard/Reports/ReportsController.cs

using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Authorization;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Reports;

/// <summary>
/// The dashboard's report pages: how the business is doing.
/// Placeholders for now: each page says it isn't ready yet.
/// </summary>
[OosUiActiveMode("run_oos")]
public class ReportsController : Controller
{
    /// <summary>The sales report. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(GeneralPermissions.ViewBusinessReports)]
    public IActionResult Sales() => View();

    /// <summary>The end of day report. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(GeneralPermissions.ViewBusinessReports)]
    public IActionResult EndOfDay() => View();
}
