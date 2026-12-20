using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using OpenOrderSystem.Core.Ui.Staff.Dashboard;

namespace OpenOrderSystem.Core.Ui.Dev.LayoutTest;

/// <summary>
/// Development-only pages for reviewing the staff dashboard layout (<c>Ui/Staff/Dashboard/_DashboardLayout.cshtml</c>)
/// at <c>/dev/layouttest</c>: an overview with sample charts, long text, a wide table, and enough distinct actions to
/// drive every nav state through <see cref="LayoutTestNav"/>. All content is placeholder. Outside the Development
/// environment every action returns 404.
/// </summary>
[OosUiActiveMode("run_oos")]
public class LayoutTestController(IWebHostEnvironment env) : Controller
{
    /// <summary>Every page here shows the test menu (<see cref="LayoutTestNav"/>) instead of the admin menu.</summary>
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        ViewData[DashboardLayoutData.NavService] = LayoutTestNav.Menu;
        base.OnActionExecuting(context);
    }

    [HttpGet]
    public IActionResult Index() => env.IsDevelopment() ? View() : NotFound();

    /// <summary>Long text, for checking that the main area scrolls while the nav stays put.</summary>
    [HttpGet]
    public IActionResult Article() => Lorem("Long article", 24);

    /// <summary>A table wider than most screens, for checking horizontal overflow in the main area.</summary>
    [HttpGet]
    public IActionResult Table() => env.IsDevelopment() ? View() : NotFound();

    /// <summary>Theme picker and preview: every token, semantic color and text color, for every theme and mode.</summary>
    [HttpGet]
    public IActionResult Themes() => env.IsDevelopment() ? View() : NotFound();

    // The actions below exist so each nav link has its own page to land on. Matching is by action, so a
    // shared action would light up the wrong item.

    [HttpGet] public IActionResult Daily() => Lorem("Daily report", 3);
    [HttpGet] public IActionResult Weekly() => Lorem("Weekly report", 3);
    [HttpGet] public IActionResult General() => Lorem("General settings", 2);
    [HttpGet] public IActionResult Email() => Lorem("Email settings", 2);
    [HttpGet] public IActionResult Sms() => Lorem("SMS settings", 2);

    /// <summary>Target of the test <c>FormLink</c>. Signs nothing out; it just proves the post and token arrive.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult SignOutTest(string? reason)
    {
        if (!env.IsDevelopment())
            return NotFound();

        TempData["LayoutTestNotice"] = $"Form link posted (reason: {reason ?? "none"}). Nothing was signed out.";
        return RedirectToAction(nameof(Index));
    }

    private IActionResult Lorem(string title, int paragraphs)
    {
        if (!env.IsDevelopment())
            return NotFound();

        ViewData["Title"] = title;
        ViewData["Paragraphs"] = paragraphs;
        return View("Lorem");
    }
}
