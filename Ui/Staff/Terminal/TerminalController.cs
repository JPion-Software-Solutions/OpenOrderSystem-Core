using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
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
///   <item><b>Guest</b>: this browser has a guest terminal cookie. Permission-driven actions work, but device
///   functionality is disabled. Served at <c>/staff/terminal/guest</c>.</item>
///   <item><b>Device enrolled</b>: the browser is an enrolled device. The fully functional terminal, served at
///   <c>/staff/terminal</c>. Not built yet.</item>
/// </list>
/// </summary>
/// <remarks>
/// <para>
/// A guest terminal's settings are stored server-side by <see cref="GuestTerminalConfigStore"/>; the browser keeps
/// only the token, in the <see cref="GuestCookie"/> cookie. The cookie lasts
/// <see cref="GuestTerminalConfigStore.RetentionDays"/> days and is renewed whenever a terminal page loads, so it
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
    GuestTerminalConfigStore guestConfigs,
    TerminalConfigValidator validator,
    IOrderQueryService queries,
    IOrderStageService stages,
    TimeProvider? timeProvider = null) : Controller
{
    /// <summary>The cookie holding a guest terminal's config token.</summary>
    public const string GuestCookie = "oos_terminal_guest";

    /// <summary>
    /// The path terminal cookies are scoped to. Not <c>/staff/terminal</c>: routes match any case, but browsers
    /// match cookie paths case-sensitively, so <c>/Staff/Terminal</c> wouldn't get the cookie.
    /// </summary>
    private const string CookiePath = "/";

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// The terminal's entry point and, for an enrolled device, the terminal itself. Other browsers are sent on:
    /// to <see cref="Guest"/> if they have a working guest config, otherwise to <see cref="Setup"/>.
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
        // with Mode = Device and the config from the device's own settings, before the guest check.

        if (await LoadGuestAsync() is not null)
            return RedirectToAction(nameof(Guest));

        return RedirectToAction(nameof(Setup));
    }

    /// <summary>
    /// Guided terminal setup: stage chain, layout and stage hues. Shows the current
    /// settings when this browser already has a guest config.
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

        var current = await LoadGuestAsync();
        return View(new TerminalSetupModel(
            chains,
            current?.Resolved.Config,
            new TerminalSetupDefaults(new TerminalLayout())));
    }

    /// <summary>
    /// Saves the wizard's settings as this browser's guest config, creating it or replacing the one it has, and
    /// sets the guest cookie.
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
        var token = Request.Cookies[GuestCookie];
        if (!await guestConfigs.UpdateAsync(token, config))
            token = await guestConfigs.CreateAsync(config);

        SetGuestCookie(token!);
        return Json(new TerminalSetupSaved(Url.Action(nameof(Guest))!));
    }

    /// <summary>
    /// Forgets this browser's terminal: deletes its guest config and cookie, and goes back to setup. A plain form
    /// post works.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reset()
    {
        await guestConfigs.DeleteAsync(Request.Cookies[GuestCookie]);
        DeleteGuestCookie();
        return RedirectToAction(nameof(Setup));
    }

    /// <summary>
    /// The guest mode terminal. Sends the browser to setup if it has no guest config, or the config's chain no
    /// longer exists.
    /// </summary>
    /// <remarks>
    /// Renders the same <c>Index</c> view as a device terminal. Only the model's source differs: here it is built
    /// from the guest config the cookie points at.
    /// </remarks>
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Guest()
    {
        if (await LoadGuestAsync() is not { } guest)
            return RedirectToAction(nameof(Setup));

        // Renew, so the cookie lapses with the stored config rather than before it.
        SetGuestCookie(guest.Token);
        return View(nameof(Index), ToPageModel(TerminalMode.Guest, guest.Resolved));
    }

    /// <summary>
    /// This browser's guest config, checked against its chain. Deletes the cookie when it points at nothing, so a
    /// pruned or broken config sends the browser back through setup.
    /// </summary>
    private async Task<(string Token, ResolvedTerminalConfig Resolved)?> LoadGuestAsync()
    {
        var token = Request.Cookies[GuestCookie];
        if (token is null)
            return null;

        var config = await guestConfigs.GetAsync(token);
        var resolved = config is null ? null : await validator.ResolveAsync(config);
        if (resolved is null)
        {
            // Unknown, pruned or malformed token, or the chain is gone. The stored config, if any, is left for
            // setup to overwrite (setup reuses the token) or for pruning.
            if (config is null)
                DeleteGuestCookie();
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
            TerminalMode.Guest,
            config,
            "Kitchen",
            IsShadowChain: false,
            stages,
            ActionsAllowed: true);
    }

    /// <summary>A stage's own hue. Stages don't carry one yet; it will come from their metadata.</summary>
    private static double? DefaultHueOf(OrderStage stage) => null;

    private void SetGuestCookie(string token) =>
        Response.Cookies.Append(GuestCookie, token, new CookieOptions
        {
            Path = CookiePath,
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            IsEssential = true, // The terminal can't work without it; it doesn't track anyone.
            Expires = _time.GetUtcNow().AddDays(GuestTerminalConfigStore.RetentionDays)
        });

    private void DeleteGuestCookie() =>
        Response.Cookies.Delete(GuestCookie, new CookieOptions { Path = CookiePath });
}
