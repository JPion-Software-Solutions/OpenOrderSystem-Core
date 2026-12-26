using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.ConfigKeys;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Ui.Staff.Dashboard;
using OpenOrderSystem.Core.Ui.Staff.Terminal;

namespace OpenOrderSystem.Core.Ui.Oos;

[OosUiActiveMode("run_oos")]
[OosUiHome]
public class OosController : Controller
{

    /// <summary>The <see cref="Site.HomeTargetRoute"/> value that serves OOS's own customer ordering UI at the site root.</summary>
    public const string UseInternalCustomerUi = "__INTERNAL_UI_ENABLED__";

    /// <summary>
    /// Starts a <see cref="Site.HomeTargetRoute"/> value that sends the site root to an external ordering provider: the rest of
    /// the value is its URL.
    /// </summary>
    public const string UseExternalCustomerUiPrefix = "__REDIRECT_TO:";

    public const string UseStaffDashboard = "__USE_STAFF_DASHBOARD__";
    
    private readonly IConfigurationStore _config;
    public OosController(IConfigurationStore config)
    {
        _config = config;
    }
    
    /// <summary>The site root: what it shows is set by <see cref="Site.HomeTargetRoute"/>.</summary>
    public async Task<IActionResult> Index()
    {
        var target = await _config.GetConfigurationAsync(Site.HomeTargetRoute);
        
        //allow customers to order directly through OOS server using a dedicated, simplified UI
        if (target == UseInternalCustomerUi) return View();
        
        //redirect customers to the external ordering provider outside the OOS server
        if (target != null && target.StartsWith(UseExternalCustomerUiPrefix))
        {
            var redirectUrl = target.Substring(UseExternalCustomerUiPrefix.Length);
            return Redirect(redirectUrl);
        }

        if (target != null && target == UseStaffDashboard)
            return RedirectToAction(nameof(DashboardController.Index), "Dashboard");
        
        return RedirectToAction(nameof(TerminalController.Index), "Terminal");
    }

    public IActionResult OrderLookup()
    {
        return View();
    }

    /// <summary>The production exception handler page (<c>UseExceptionHandler("/oos/Error")</c>).</summary>
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
