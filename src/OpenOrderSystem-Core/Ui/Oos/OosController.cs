using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Services.Config;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Ui.Staff.Terminal;

namespace OpenOrderSystem.Core.Ui.Oos;

[OosUiActiveMode("run_oos")]
[OosUiHome]
public class OosController : Controller
{
    private readonly IConfigurationStore _config;
    public OosController(IConfigurationStore config)
    {
        _config = config;
    }
    
    /// <summary>The site root: what it shows is set by <see cref="SiteConfigKeys.CustomerUi"/>.</summary>
    public async Task<IActionResult> Index()
    {
        var customerUi = await _config.GetConfigurationAsync(SiteConfigKeys.CustomerUi);
        
        //allow customers to order directly through OOS server using a dedicated, simplified UI
        if (customerUi == SiteConfigKeys.UseInternalCustomerUi) return View();
        
        //redirect customers to the external ordering provider outside the OOS server
        if (customerUi != null && customerUi.StartsWith(SiteConfigKeys.UseExternalCustomerUiPrefix))
        {
            var redirectUrl = customerUi.Substring(SiteConfigKeys.UseExternalCustomerUiPrefix.Length);
            return Redirect(redirectUrl);
        }
        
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
