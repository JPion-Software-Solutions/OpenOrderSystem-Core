// OpenOrderSystem.Core/Ui/Staff/Dashboard/Catalog/CatalogController.cs

using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Authorization;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Catalog;

/// <summary>
/// The dashboard's catalog pages: what the store sells.
/// Placeholders for now: each page says it isn't ready yet.
/// </summary>
[OosUiActiveMode("run_oos")]
public class CatalogController : Controller
{
    /// <summary>The products page. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(CatalogPermissions.ManageCatalog)]
    public IActionResult Products() => View();

    /// <summary>The options page: choices customers make for a product. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(CatalogPermissions.ManageCatalog)]
    public IActionResult Options() => View();

    /// <summary>The categories page: the groups products are listed in. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(CatalogPermissions.ManageCatalog)]
    public IActionResult Categories() => View();

    /// <summary>The media page: pictures for products and categories. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(CatalogPermissions.ManageCatalog)]
    public IActionResult Media() => View();

    /// <summary>The promotions page: coupons and discounts. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(CatalogPermissions.ManagePromotions)]
    public IActionResult Promotions() => View();
}
