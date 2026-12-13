using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace OpenOrderSystem.Core.Ui.Dev.WizardTest;

/// <summary>
/// Development-only page for reviewing the shared wizard (<c>_WizardLayout</c>, <c>wizard.css</c>,
/// <c>wizard.js</c>) with placeholder steps. <c>/dev/wizardtest</c>. Finish posts back here and nothing is saved.
/// Outside the Development environment both actions return 404.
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
}
