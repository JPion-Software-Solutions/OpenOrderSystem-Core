// OpenOrderSystem.Core/Ui/Staff/Dashboard/Ordering/OrderingController.cs

using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Authorization;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Ordering;

/// <summary>
/// The dashboard's ordering pages: the orders and how they move through the shop.
/// Placeholders for now: each page says it isn't ready yet.
/// </summary>
[OosUiActiveMode("run_oos")]
public class OrderingController : Controller
{
    /// <summary>The orders page: finding, viewing and changing any order. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(OrderingPermissions.ManageOrders)]
    public IActionResult Orders() => View();

    /// <summary>The stages page: the stage chain orders move through. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(OrderingPermissions.ManageStages)]
    public IActionResult Stages() => View();
}
