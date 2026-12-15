using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.Devices;
using OpenOrderSystem.Core.Services.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Queries;
using OpenOrderSystem.Core.Services.Ordering.Queries.Dto;
using OpenOrderSystem.Core.Services.Ordering.Queries.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Stages;
using OpenOrderSystem.Core.Services.Ordering.Stages.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Interfaces;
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
/// Orders and the queue are read once, when the page loads. The page doesn't refresh itself from here: live updates
/// will come through the API.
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
    ITimekeepingService timekeeping,
    ITimeNormalizationService timeNormalization,
    IConfigurationStore configStore,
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
    public async Task<IActionResult> Index()
    {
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
            if (view is null || !view.IsValid)
                continue; // Deleted between the two reads, or not set up correctly: a terminal can't follow it.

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
        return View(nameof(Index), await BuildPageModelAsync(TerminalMode.Unenrolled, terminal.Resolved));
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

    /// <summary>
    /// The terminal page for a config: its stages with their hues and orders, and the queue when the header shows.
    /// </summary>
    private async Task<TerminalPageModel> BuildPageModelAsync(TerminalMode mode, ResolvedTerminalConfig resolved)
    {
        var (config, chain) = (resolved.Config, resolved.Chain);
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(await timeNormalization.GetLocalTimezoneId());

        // Every order still in progress, whenever it was placed, but only today's completed ones: the terminal
        // stage keeps every order ever completed.
        var today = await queries.GetCurrentBusinessDayAsync();
        var board = await queries.GetStageBoardAsync(chain.Header.Id,
            new OrderStageFilter { BusinessDay = today, BusinessDayLimitsCompletedOnly = true });
        var ordersByStage = board?.Stages.ToDictionary(c => c.StageId, c => c.Orders)
                            ?? new Dictionary<Guid, IReadOnlyList<OrderSummary>>();

        var stageViews = chain.Stages.Select(s =>
        {
            var flags = chain.EffectiveFlags(s);
            var hue = config.StageHues.TryGetValue(s.Id, out var own) ? own : DefaultHueOf(s);
            var orders = ordersByStage.GetValueOrDefault(s.Id) ?? [];
            return new TerminalStageView(
                s.Id,
                s.Name,
                flags.HasFlag(OrderStageFlags.IsInitial),
                flags.HasFlag(OrderStageFlags.IsTerminal),
                flags.HasFlag(OrderStageFlags.IsCollapsed),
                flags.HasFlag(OrderStageFlags.PlaysAudibleSound),
                hue is { } h ? StageHue.ToCss(h) : null,
                orders.Select(o => ToCard(o, timeZone)).ToList());
        }).ToList();

        return new TerminalPageModel(
            mode,
            config,
            chain.Header.Name,
            chain.Header.IsShadow,
            stageViews,
            resolved.ActionsAllowed,
            config.Layout.ShowHeader ? await BuildQueueAsync(chain, today, timeZone) : null,
            (int)(await OrderingConfigKeys.GetTickIntervalAsync(configStore)).TotalSeconds);
    }

    /// <summary>How many upcoming slots the header's queue strip shows.</summary>
    private const int QueueSlotsShown = 8;

    /// <summary>
    /// The orders queued for this chain and the next <see cref="QueueSlotsShown"/> slots they can go into. A slot
    /// within the lead time is left out: its orders have already been promoted into their stage.
    /// </summary>
    private async Task<TerminalQueueView> BuildQueueAsync(OrderStageChainView chain, DateOnly today, TimeZoneInfo timeZone)
    {
        var lead = await timekeeping.GetLeadTimeAsync();
        var now = _time.GetUtcNow();

        // Queued orders whose entry stage shows on this chain; on a shadow chain, one before its first anchor doesn't.
        var queued = (await queries.GetQueueAsync())
            .Where(o => o.Queue is { } q && chain.Resolve(q.EntryStageId) is not null)
            .Select(o => o.Queue!.ScheduledFor)
            .ToList();
        var perSlot = queued.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
        DateTimeOffset? next = queued.Count == 0 ? null : queued.Min();

        var slots = (await timekeeping.GetSlotsAsync(today))
            .Where(s => s.Slot - lead > now)
            .Take(QueueSlotsShown)
            .Select(s => new TerminalQueueSlot(
                TimeZoneInfo.ConvertTime(s.Slot, timeZone),
                perSlot.GetValueOrDefault(s.Slot),
                s.Capacity,
                s.Slot == next))
            .ToList();

        return new TerminalQueueView(queued.Count, next - lead, slots);
    }

    private static TerminalOrderCard ToCard(OrderSummary order, TimeZoneInfo timeZone) => new(
        order.Id,
        order.OrderNumber,
        order.CustomerShortName,
        TimeZoneInfo.ConvertTime(order.AssignedTimeSlot, timeZone),
        DisplayOrigin(order.OrderOrigin),
        order.StageEnteredAt,
        order.StageAdvanceTime,
        order.Lines.Select(ToCardLine).ToList(),
        string.IsNullOrWhiteSpace(order.OrderComments) ? null : order.OrderComments);

    private static TerminalOrderLine ToCardLine(OrderLineView line)
    {
        // A variant named like its product, or not named, adds nothing.
        var name = string.IsNullOrWhiteSpace(line.VariantName)
                   || string.Equals(line.VariantName, line.ProductName, StringComparison.OrdinalIgnoreCase)
            ? line.ProductName
            : $"{line.ProductName} ({line.VariantName})";

        var changes = line.Options
            .Where(o => o.SelectionState != OptionSelectionState.Included)
            .Select(o => o.SelectionState == OptionSelectionState.Removed
                ? $"No {o.OptionName}"
                : o.Quantity == 1m ? $"Add {o.OptionName}" : $"Add {o.Quantity:0.##}× {o.OptionName}")
            .ToList();

        return new TerminalOrderLine(line.Quantity, name, changes,
            string.IsNullOrWhiteSpace(line.LineComments) ? null : line.LineComments);
    }

    /// <summary>An order origin for display: <c>online</c> as <c>Online</c>.</summary>
    private static string DisplayOrigin(string origin) =>
        string.IsNullOrEmpty(origin) ? origin : char.ToUpperInvariant(origin[0]) + origin[1..];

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
