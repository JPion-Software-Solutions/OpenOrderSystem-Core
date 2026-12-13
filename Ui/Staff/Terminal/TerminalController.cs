using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Devices;
using OpenOrderSystem.Core.Services.Ordering.Queries.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Stages.Interfaces;
using OpenOrderSystem.Core.Services.Permissions.Authorization;
using OpenOrderSystem.Core.Services.UI.Terminal;
using OpenOrderSystem.Core.Ui.Staff.Permissions;
using OpenOrderSystem.Core.Ui.Staff.Terminal.Models;

namespace OpenOrderSystem.Core.Ui.Staff.Terminal;

/// <summary>
/// The staff order terminal. A terminal is in one of three states:
/// <list type="bullet">
///   <item><b>Uninitialized</b>: this browser has no terminal cookie. The user is sent to the setup wizard.</item>
///   <item><b>Unenrolled</b>: this browser has an unenrolled terminal cookie. Served at
///   <c>/staff/terminal/unenrolled</c>.</item>
///   <item><b>Enrolled</b>: the browser is an enrolled device. Served at <c>/staff/terminal</c>. Not built yet.</item>
/// </list>
/// Unenrolled and enrolled terminals work the same. They differ only in where the settings live and in that only an
/// enrolled terminal counts towards the system being ready to accept orders.
/// </summary>
/// <remarks>
/// <para>
/// An unenrolled terminal's settings are stored server-side by <see cref="UnenrolledTerminalConfigStore"/>; the browser keeps
/// only the token, in the <see cref="UnenrolledCookie"/> cookie. The cookie lasts
/// <see cref="UnenrolledTerminalConfigStore.RetentionDays"/> days and is renewed whenever a terminal page loads, so it
/// lapses together with the stored config.
/// </para>
/// <para>
/// Every action needs <see cref="TerminalPermissions.ViewOrderTerminal"/>, device or not: a device credential never
/// stands in for a signed-in user.
/// </para>
/// </remarks>
[OosUiActiveMode("run_oos")]
[RequiresPermission(TerminalPermissions.ViewOrderTerminal)]
public class TerminalController(
    UnenrolledTerminalConfigStore unenrolledConfigs,
    TerminalConfigValidator validator,
    IOrderQueryService queries,
    IOrderStageService stages,
    PrinterDirectory printers,
    TimeProvider? timeProvider = null) : Controller
{
    /// <summary>The cookie holding a unenrolled terminal's config token.</summary>
    public const string UnenrolledCookie = "oos_terminal_unenrolled";

    /// <summary>
    /// The path terminal cookies are scoped to. Not <c>/staff/terminal</c>: routes match any case, but browsers
    /// match cookie paths case-sensitively, so <c>/Staff/Terminal</c> wouldn't get the cookie.
    /// </summary>
    private const string CookiePath = "/";

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// The terminal's entry point and, for an enrolled device, the terminal itself. Other browsers are sent on:
    /// to <see cref="Unenrolled"/> if they have a working unenrolled config, otherwise to <see cref="Setup"/>.
    /// </summary>
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Index(
        TerminalOrientation orientation = TerminalOrientation.Landscape,
        bool header = true)
    {
        // TEMPORARY: renders sample data so the view can be designed. Remove this line, the two parameters and
        // DesignSampleModel once the device terminal is built.
        return View(DesignSampleModel(orientation, header));

        // Device enrollment isn't built yet. Once it is, a valid device cookie renders the full terminal here,
        // with Mode = Enrolled and the config from the device's own settings, before the unenrolled check.

        if (await LoadUnenrolledAsync() is not null)
            return RedirectToAction(nameof(Unenrolled));

        return RedirectToAction(nameof(Setup));
    }

    /// <summary>
    /// Guided terminal setup: stage chain, layout, stage hues and default printer. Shows the current
    /// settings when this browser already has a unenrolled config.
    /// </summary>
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Setup()
    {
        var chains = new List<SetupChainOption>();
        foreach (var chain in await queries.GetStageChainsAsync())
        {
            var view = await stages.GetChainViewAsync(chain.HeaderId);
            if (view is null)
                continue; // Deleted between the two reads.

            chains.Add(new SetupChainOption(
                chain.HeaderId,
                chain.Name,
                chain.Description,
                chain.IsShadow,
                view.Stages.Select(s =>
                {
                    var flags = view.EffectiveFlags(s);
                    return new SetupStageOption(
                        s.Id,
                        s.Name,
                        flags.HasFlag(OrderStageFlags.IsInitial),
                        flags.HasFlag(OrderStageFlags.IsTerminal),
                        DefaultHueOf(s));
                }).ToList()));
        }

        var printerOptions = (await printers.ListAsync())
            .Select(p => new SetupPrinterOption(p.Id, p.Name))
            .ToList();

        var current = await LoadUnenrolledAsync();
        return View(new TerminalSetupModel(
            chains,
            current?.Resolved.Config,
            new TerminalSetupDefaults(new TerminalLayout()),
            printerOptions));
    }

    /// <summary>
    /// Saves the wizard's settings as this browser's unenrolled config, creating it or replacing the one it has, and
    /// sets the unenrolled cookie.
    /// </summary>
    /// <remarks>
    /// Takes the <see cref="TerminalConfig"/> as a JSON body; send the antiforgery token in the
    /// <c>RequestVerificationToken</c> header. Enums are sent by name (<c>"Portrait"</c>).
    /// Returns <see cref="TerminalSetupSaved"/> on success, or 400 with a validation problem whose error keys are
    /// the config's property paths (<c>ChainId</c>, <c>Layout.Orientation</c>, <c>StageHues[{stageId}]</c>, ...).
    /// </remarks>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Setup([FromBody] TerminalConfig? config)
    {
        if (!ModelState.IsValid || config is null)
        {
            if (config is null && ModelState.IsValid)
                ModelState.AddModelError(string.Empty, "Send the terminal settings as JSON.");
            return ValidationProblem(ModelState);
        }

        foreach (var (key, messages) in await validator.ValidateAsync(config))
            foreach (var message in messages)
                ModelState.AddModelError(key, message);
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        // Keep the token this browser has, so its config is edited in place rather than a new one left behind.
        var token = Request.Cookies[UnenrolledCookie];
        if (!await unenrolledConfigs.UpdateAsync(token, config))
            token = await unenrolledConfigs.CreateAsync(config);

        SetUnenrolledCookie(token!);
        return Json(new TerminalSetupSaved(Url.Action(nameof(Unenrolled))!));
    }

    /// <summary>
    /// Forgets this browser's terminal: deletes its unenrolled config and cookie, and goes back to setup. A plain form
    /// post works.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reset()
    {
        await unenrolledConfigs.DeleteAsync(Request.Cookies[UnenrolledCookie]);
        DeleteUnenrolledCookie();
        return RedirectToAction(nameof(Setup));
    }

    /// <summary>
    /// The unenrolled terminal. Sends the browser to setup if it has no unenrolled config, or the config's chain no
    /// longer exists.
    /// </summary>
    /// <remarks>
    /// Renders the same <c>Index</c> view as a device terminal. Only the model's source differs: here it is built
    /// from the unenrolled config the cookie points at.
    /// </remarks>
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Unenrolled()
    {
        if (await LoadUnenrolledAsync() is not { } terminal)
            return RedirectToAction(nameof(Setup));

        // Renew, so the cookie lapses with the stored config rather than before it.
        SetUnenrolledCookie(terminal.Token);
        return View(nameof(Index), ToPageModel(TerminalMode.Unenrolled, terminal.Resolved));
    }

    /// <summary>
    /// This browser's unenrolled config, checked against its chain. Deletes the cookie when it points at nothing, so a
    /// pruned or broken config sends the browser back through setup.
    /// </summary>
    private async Task<(string Token, ResolvedTerminalConfig Resolved)?> LoadUnenrolledAsync()
    {
        var token = Request.Cookies[UnenrolledCookie];
        if (token is null)
            return null;

        var config = await unenrolledConfigs.GetAsync(token);
        var resolved = config is null ? null : await validator.ResolveAsync(config);
        if (resolved is null)
        {
            // Unknown, pruned or malformed token, or the chain is gone. The stored config, if any, is left for
            // setup to overwrite (setup reuses the token) or for pruning.
            if (config is null)
                DeleteUnenrolledCookie();
            return null;
        }

        return (token, resolved);
    }

    private static TerminalPageModel ToPageModel(TerminalMode mode, ResolvedTerminalConfig resolved)
    {
        var (config, chain) = (resolved.Config, resolved.Chain);

        var stageViews = chain.Stages.Select(s =>
        {
            var flags = chain.EffectiveFlags(s);
            var hue = config.StageHues.TryGetValue(s.Id, out var own) ? own : DefaultHueOf(s);
            return new TerminalStageView(
                s.Id,
                s.Name,
                flags.HasFlag(OrderStageFlags.IsInitial),
                flags.HasFlag(OrderStageFlags.IsTerminal),
                flags.HasFlag(OrderStageFlags.IsCollapsed),
                flags.HasFlag(OrderStageFlags.PlaysAudibleSound),
                hue is { } h ? StageHue.ToCss(h) : null);
        }).ToList();

        return new TerminalPageModel(
            mode,
            config,
            chain.Header.Name,
            chain.Header.IsShadow,
            stageViews,
            resolved.ActionsAllowed);
    }

    /// <summary>
    /// TEMPORARY: a made-up terminal page for designing the view: a four-stage kitchen chain with hues and
    /// actions allowed. Remove with the sample return in <see cref="Index"/>.
    /// </summary>
    private static TerminalPageModel DesignSampleModel(TerminalOrientation orientation, bool showHeader)
    {
        var config = new TerminalConfig
        {
            ChainId = Guid.Empty,
            Layout = new TerminalLayout(orientation, showHeader),
            DefaultPrinterId = Guid.CreateVersion7()
        };

        List<TerminalStageView> stages =
        [
            new(Guid.NewGuid(), "Received", IsInitial: true, IsTerminal: false, IsCollapsed: false,
                PlaysAudibleSound: true, Hue: "250"),
            new(Guid.NewGuid(), "Preparing", IsInitial: false, IsTerminal: false, IsCollapsed: false,
                PlaysAudibleSound: false, Hue: "75"),
            new(Guid.NewGuid(), "Ready", IsInitial: false, IsTerminal: false, IsCollapsed: false,
                PlaysAudibleSound: false, Hue: "145"),
            new(Guid.NewGuid(), "Picked up", IsInitial: false, IsTerminal: true, IsCollapsed: true,
                PlaysAudibleSound: false, Hue: "328")
        ];

        return new TerminalPageModel(
            TerminalMode.Unenrolled,
            config,
            "Kitchen",
            IsShadowChain: false,
            stages,
            ActionsAllowed: true);
    }

    /// <summary>A stage's own hue, from its metadata, or <see langword="null"/> when it has none.</summary>
    private static double? DefaultHueOf(OrderStage stage) => StageHue.FromMetadata(stage);

    private void SetUnenrolledCookie(string token) =>
        Response.Cookies.Append(UnenrolledCookie, token, new CookieOptions
        {
            Path = CookiePath,
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            IsEssential = true, // The terminal can't work without it; it doesn't track anyone.
            Expires = _time.GetUtcNow().AddDays(UnenrolledTerminalConfigStore.RetentionDays)
        });

    private void DeleteUnenrolledCookie() =>
        Response.Cookies.Delete(UnenrolledCookie, new CookieOptions { Path = CookiePath });
}
