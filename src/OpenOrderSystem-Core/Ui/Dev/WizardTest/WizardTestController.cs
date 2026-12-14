using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Services.UI.Terminal;
using OpenOrderSystem.Core.Ui.Staff.Terminal.Models;

namespace OpenOrderSystem.Core.Ui.Dev.WizardTest;

/// <summary>
/// Development-only pages for reviewing the shared wizard (<c>_WizardLayout</c>, <c>wizard.css</c>,
/// <c>wizard.js</c>): <c>/dev/wizardtest</c> with placeholder steps, and <c>/dev/wizardtest/setup</c> with the real
/// terminal setup view on sample data, without signing in. Finish posts back here and nothing is saved. Outside the
/// Development environment every action returns 404.
/// </summary>
[OosUiActiveMode("run_oos")]
public class WizardTestController(IWebHostEnvironment env) : Controller
{
    [HttpGet]
    public IActionResult Index() => env.IsDevelopment() ? View() : NotFound();

    /// <summary>
    /// Saves nothing. Waits a moment so the busy state shows, then succeeds, or returns a validation problem with an
    /// error for steps 2 and 3 and one no step owns when the body has <c>showErrors: true</c>.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index([FromBody] JsonElement body)
    {
        if (!env.IsDevelopment())
            return NotFound();

        await Task.Delay(800);

        if (body.TryGetProperty("showErrors", out var showErrors) && showErrors.ValueKind == JsonValueKind.True)
        {
            ModelState.AddModelError("Choice", "That option isn't available right now. Pick another.");
            ModelState.AddModelError("Details.Name", "Lorem ipsum names must be unique.");
            ModelState.AddModelError(string.Empty, "Something went wrong that no step owns.");
            return ValidationProblem(ModelState);
        }

        return Json(new { });
    }

    /// <summary>
    /// The terminal setup view on sample chains and printers. <c>?editing=true</c> starts from saved settings, as
    /// when changing an existing terminal (its "Forget this terminal" button goes nowhere here).
    /// </summary>
    [HttpGet]
    public IActionResult Setup(bool editing = false)
    {
        if (!env.IsDevelopment())
            return NotFound();

        var kitchen = new SetupChainOption(Guid.NewGuid(), "Kitchen", "Every order, from received to picked up.", false,
        [
            new(Guid.NewGuid(), "Received", true, false, null),
            new(Guid.NewGuid(), "Preparing", false, false, null),
            new(Guid.NewGuid(), "Baking", false, false, 30), // Has its own color.
            new(Guid.NewGuid(), "Ready", false, false, null),
            new(Guid.NewGuid(), "Picked up", false, true, null),
        ]);
        var board = new SetupChainOption(Guid.NewGuid(), "Pickup board", "", true,
        [
            new(Guid.NewGuid(), "Getting ready", true, false, null),
            new(Guid.NewGuid(), "Ready to collect", false, true, null),
        ]);
        var printer = new SetupPrinterOption(Guid.NewGuid(), "Kitchen Printer");

        var current = editing
            ? new TerminalConfig
            {
                ChainId = kitchen.Id,
                Layout = new TerminalLayout(TerminalOrientation.Portrait, ShowHeader: false),
                StageHues = new Dictionary<Guid, double> { [kitchen.Stages[0].Id] = 200 },
                DefaultPrinterId = printer.Id
            }
            : null;

        return View("/Ui/Staff/Terminal/Setup.cshtml", new TerminalSetupModel(
            [kitchen, board],
            current,
            new TerminalSetupDefaults(new TerminalLayout()),
            [printer, new SetupPrinterOption(Guid.NewGuid(), "Front Counter Printer")]));
    }

    /// <summary>Saves nothing: the preview's Finish lands here.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Setup([FromBody] JsonElement body) =>
        env.IsDevelopment() ? Json(new { }) : NotFound();
}
