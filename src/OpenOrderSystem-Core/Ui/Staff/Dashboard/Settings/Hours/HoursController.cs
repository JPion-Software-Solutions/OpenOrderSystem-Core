// OpenOrderSystem.Core/Ui/Staff/Dashboard/Settings/Hours/HoursController.cs

using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Channels;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;
using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Authorization;
using OpenOrderSystem.Core.Services.QuartzScheduler.Interfaces;
using OpenOrderSystem.Core.Services.UI.Nav;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.Hours;

/// <summary>
/// The hours pages, one per tab: General (time zone, end of day, main weekly hours), Channel hours and Holidays.
/// Every page reads and writes the schedules stored under <see cref="OrderingConfigKeys.Schedules"/>; each save
/// changes only what its tab shows.
/// </summary>
/// <remarks>
/// The main schedule is the first one without channels (<see cref="ScheduleSet.Resolve"/> with no channel). A
/// channel's hours only ever narrow the main hours (<see cref="ScheduleSet.GetWindow"/>), so closing the main
/// schedule for a holiday closes every channel.
/// </remarks>
[OosUiActiveMode("run_oos")]
[NavOwner(DashboardNav.Keys.SettingsHours)]
[RequiresPermission(GeneralPermissions.ManageStoreHours)]
public class HoursController(
    IConfigurationStore config,
    ITimeNormalizationService time,
    IJobScheduleService jobSchedule,
    IOrderChannelCatalog channels,
    CurrentUserPermissions permissions,
    ILogger<HoursController> logger)
    : Controller
{
    /// <summary>TempData key for the message shown after a save.</summary>
    public const string SavedMessageKey = "HoursSaved";

    /// <summary>ViewData key for which tab is showing: <c>general</c>, <c>channels</c> or <c>holidays</c>.</summary>
    public const string TabKey = "HoursTab";

    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    // ---- General -------------------------------------------------------------------------------------------------

    /// <summary>The General tab.</summary>
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var hours = await LoadAsync();
        return GeneralView(new HoursGeneralDto
        {
            TimeZone = hours.TimeZoneId,
            EndOfDay = hours.EndOfDay,
            Days = HoursDayDto.Week(hours.Main),
        }, hours);
    }

    /// <summary>
    /// Saves the General tab. Changing the time zone or end of day reschedules the nightly jobs. An end of day that
    /// would stop saved hours from working (closing after it) is refused, naming them.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(HoursGeneralDto dto)
    {
        var hours = await LoadAsync();

        if (dto.TimeZone is { } zone && !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
            ModelState.AddModelError(nameof(dto.TimeZone), "Choose a time zone from the list.");

        var endOfDay = dto.EndOfDay ?? hours.EndOfDay;
        if (dto.Days.Count != 7)
            ModelState.AddModelError(string.Empty, "The weekly hours are incomplete. Reload the page and try again.");
        else
            for (var d = 0; d < 7; d++)
                HoursRules.ValidateTimes(ModelState, dto.Days[d].Open, dto.Days[d].Start, dto.Days[d].End, $"Days[{d}]",
                    endOfDay, Culture, HoursRules.PastMidnightHere);

        if (endOfDay != hours.EndOfDay &&
            HoursRules.BrokenByEndOfDay(hours.Set, endOfDay, hours.Today, channels, Culture) is { Count: > 0 } broken)
        {
            ModelState.AddModelError(nameof(dto.EndOfDay),
                $"With the day ending at {HoursText.Time(endOfDay, Culture)}, these hours would close before they " +
                $"open: {string.Join(", ", broken)}. Change them first, or choose a later time.");
        }

        if (!ModelState.IsValid)
            return GeneralView(dto, hours);

        var main = hours.Main ?? new Schedule { Name = "Store" };
        var updated = new Schedule
        {
            Name = main.Name,
            Description = main.Description,
            Channels = null,
            Days = HoursDayDto.ToWeek(dto.Days),
            Overrides = main.Overrides,
        };
        var schedules = hours.Set.Schedules.ToList();
        if (hours.MainIndex is { } index) schedules[index] = updated;
        else schedules.Insert(0, updated);

        if (!await SaveSchedulesAsync(schedules))
            return GeneralView(dto, hours);

        var rescheduled = false;
        if (endOfDay != hours.EndOfDay)
        {
            if (await config.SetConfigurationAsync(OrderingConfigKeys.EndOfDay, endOfDay, Options()) is null)
                ModelState.AddModelError(nameof(dto.EndOfDay), "When the business day ends is locked by the system administrator.");
            else
                rescheduled = true;
        }

        if (dto.TimeZone is { } newZone && newZone != hours.TimeZoneId)
        {
            try
            {
                await time.SetLocalTimezone(newZone);
                rescheduled = true;
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or InvalidOperationException)
            {
                logger.LogWarning(ex, "Hours: couldn't change the time zone to {Zone}.", newZone);
                ModelState.AddModelError(nameof(dto.TimeZone), "The time zone couldn't be changed.");
            }
        }

        if (!ModelState.IsValid)
            return GeneralView(dto, await LoadAsync());

        var message = "Hours saved.";
        if (rescheduled && !await RescheduleNightlyJobsAsync())
            message = "Hours saved. The nightly jobs will move to the new time the next time the app starts.";

        TempData[SavedMessageKey] = message;
        return RedirectToAction(nameof(Index));
    }

    private ViewResult GeneralView(HoursGeneralDto dto, StoredHours hours)
    {
        ViewData[TabKey] = "general";
        ViewData[nameof(StoredHours)] = hours;
        return View(nameof(Index), dto);
    }

    // ---- Channel hours -------------------------------------------------------------------------------------------

    /// <summary>The Channel hours tab: a card per channel schedule.</summary>
    [HttpGet]
    public async Task<IActionResult> Channels() => await ChannelsViewAsync(await LoadAsync(), posted: null);

    /// <summary>Adds or changes one channel's hours, from its dialog.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequiresPermission(GeneralPermissions.ManageChannelSchedules)]
    public async Task<IActionResult> Channels(ChannelHoursDto dto)
    {
        var hours = await LoadAsync();

        var index = dto.OriginalChannel is { } original ? hours.Set.Schedules.FindIndex(s => s.Channels?.Contains(original) == true) : -1;
        if (dto.OriginalChannel is not null && index < 0)
            ModelState.AddModelError(string.Empty, "These hours were removed while you were editing them. Reload the page.");

        if (dto.Channel is { } channel)
        {
            var known = channels.Find(channel) is not null
                        || string.Equals(channel, dto.OriginalChannel, StringComparison.OrdinalIgnoreCase);
            if (!known)
                ModelState.AddModelError(nameof(dto.Channel), "Choose a channel from the list.");
            else if (hours.Set.Schedules.Where((_, i) => i != index).Any(s => s.Channels?.Contains(channel) == true))
                ModelState.AddModelError(nameof(dto.Channel),
                    $"{HoursText.ChannelName(channel, channels)} already has its own hours. Edit those instead.");
        }

        if (dto.Days.Count != 7)
            ModelState.AddModelError(string.Empty, "The weekly hours are incomplete. Reload the page and try again.");
        else
            for (var d = 0; d < 7; d++)
                HoursRules.ValidateTimes(ModelState, dto.Days[d].Open, dto.Days[d].Start, dto.Days[d].End, $"Days[{d}]",
                    hours.EndOfDay, Culture);

        if (!ModelState.IsValid)
            return await ChannelsViewAsync(hours, dto);

        var key = dto.Channel!.ToLowerInvariant();
        var existing = index >= 0 ? hours.Set.Schedules[index] : null;

        // A schedule saved before channels were picked from a list can name several; only the edited one changes.
        var keys = new HashSet<string>(existing?.Channels ?? [], StringComparer.OrdinalIgnoreCase);
        if (dto.OriginalChannel is not null) keys.Remove(dto.OriginalChannel);
        keys.Add(key);

        var schedule = new Schedule
        {
            Name = dto.Name!.Trim(),
            Description = existing?.Description ?? string.Empty,
            Channels = keys,
            Days = HoursDayDto.ToWeek(dto.Days),
            Overrides = existing?.Overrides ?? [],
        };

        var schedules = hours.Set.Schedules.ToList();
        if (index >= 0) schedules[index] = schedule;
        else schedules.Add(schedule);

        if (!await SaveSchedulesAsync(schedules))
            return await ChannelsViewAsync(hours, dto);

        TempData[SavedMessageKey] = $"{schedule.Name} saved.";
        return RedirectToAction(nameof(Channels));
    }

    /// <summary>Removes a channel's hours, so it goes back to the main hours.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequiresPermission(GeneralPermissions.ManageChannelSchedules)]
    public async Task<IActionResult> RemoveChannel(string channel)
    {
        var hours = await LoadAsync();
        var schedules = hours.Set.Schedules.ToList();
        var removed = schedules.FirstOrDefault(s => s.Channels?.Contains(channel) == true);

        if (removed is not null)
        {
            schedules.Remove(removed);
            if (!await SaveSchedulesAsync(schedules))
                return await ChannelsViewAsync(hours, posted: null);
            TempData[SavedMessageKey] = $"{removed.Name} removed. That channel now uses the main hours.";
        }

        return RedirectToAction(nameof(Channels));
    }

    /// <summary>Everything the Channel hours tab shows.</summary>
    /// <param name="Cards">A card per channel schedule.</param>
    /// <param name="Channels">The channels that can be picked.</param>
    /// <param name="New">The add dialog's starting values: the main weekly hours.</param>
    /// <param name="CanEdit">Whether the user can change channel hours, or only see them.</param>
    /// <param name="Posted">The form that failed validation, shown again in its dialog with its errors.</param>
    /// <param name="HasMain">Whether main hours exist; without them, no channel takes orders.</param>
    public sealed record ChannelsPage(
        IReadOnlyList<ChannelCard> Cards,
        IReadOnlyList<OrderChannel> Channels,
        ChannelHoursDto New,
        bool CanEdit,
        ChannelHoursDto? Posted,
        bool HasMain);

    /// <summary>One channel schedule's card.</summary>
    /// <param name="Name">The schedule's name.</param>
    /// <param name="ChannelNames">The channels it applies to, by their shown names.</param>
    /// <param name="Week">Its weekly hours, summarized.</param>
    /// <param name="Edit">Its edit dialog's starting values.</param>
    public sealed record ChannelCard(
        string Name,
        IReadOnlyList<string> ChannelNames,
        IReadOnlyList<(string Days, string Hours)> Week,
        ChannelHoursDto Edit);

    private async Task<IActionResult> ChannelsViewAsync(StoredHours hours, ChannelHoursDto? posted)
    {
        var cards = hours.Set.Schedules
            .Where(s => s.Channels is { Count: > 0 })
            .Select(s =>
            {
                var first = s.Channels!.Order(StringComparer.Ordinal).First();
                return new ChannelCard(
                    s.Name,
                    s.Channels!.Select(c => HoursText.ChannelName(c, channels)).Order().ToList(),
                    HoursText.Week(s.Days, Culture),
                    new ChannelHoursDto { OriginalChannel = first, Channel = first, Name = s.Name, Days = HoursDayDto.Week(s) });
            })
            .ToList();

        ViewData[TabKey] = "channels";
        return View(nameof(Channels), new ChannelsPage(
            cards,
            channels.Channels,
            new ChannelHoursDto { Days = HoursDayDto.Week(hours.Main) },
            await permissions.HasAsync(GeneralPermissions.ManageChannelSchedules),
            posted,
            hours.Main is not null));
    }

    // ---- Holidays ------------------------------------------------------------------------------------------------

    /// <summary>The Holidays tab: upcoming dates with different hours.</summary>
    [HttpGet]
    public async Task<IActionResult> Holidays() => await HolidaysViewAsync(await LoadAsync(), posted: null);

    /// <summary>
    /// Adds or changes a holiday. The main hours are always set. Each channel keeps its usual hours (cut to the
    /// holiday's), copies the holiday's, gets its own, or closes; only users who can manage channel hours change those.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Holidays(HolidayDto dto)
    {
        var hours = await LoadAsync();
        var canEditChannels = await permissions.HasAsync(GeneralPermissions.ManageChannelSchedules);

        if (hours.Main is null)
            ModelState.AddModelError(string.Empty, "Set the main hours on the General tab first.");

        if (dto.Date is { } date)
        {
            if (date < hours.Today)
                ModelState.AddModelError(nameof(dto.Date), "This date has already passed.");
            else if (date != dto.OriginalDate && hours.Set.Schedules.Any(s => s.Overrides.Any(o => o.Date == date)))
                ModelState.AddModelError(nameof(dto.Date),
                    $"{HoursText.Date(date, Culture)} already has holiday hours. Edit that one instead.");
        }

        HoursRules.ValidateTimes(ModelState, dto.Open, dto.Start, dto.End, string.Empty, hours.EndOfDay, Culture);

        var mainWindow = dto.ToScheduleDay().GetWindow(hours.EndOfDay);
        if (dto.Open && canEditChannels)
        {
            for (var i = 0; i < dto.Channels.Count; i++)
            {
                var entry = dto.Channels[i];
                if (entry.Mode != HolidayChannelMode.Custom) continue;

                var prefix = $"{nameof(dto.Channels)}[{i}]";
                HoursRules.ValidateTimes(ModelState, true, entry.Start, entry.End, prefix, hours.EndOfDay, Culture);
                if (entry is { Start: { } s, End: { } e } && mainWindow is { } main &&
                    new ScheduleDay(s, e).GetWindow(hours.EndOfDay) is { } own &&
                    (own.Open < main.Open || own.Close > main.Close))
                {
                    ModelState.AddModelError($"{prefix}.End", "Must be within the store's hours that day.");
                }
            }
        }

        if (!ModelState.IsValid)
            return await HolidaysViewAsync(hours, dto);

        var day = dto.Date!.Value;
        var original = dto.OriginalDate ?? day;
        var mainDay = dto.ToScheduleDay();
        var name = dto.CleanName;

        foreach (var schedule in hours.Set.Schedules)
        {
            if (ReferenceEquals(schedule, hours.Main))
            {
                schedule.Overrides.RemoveAll(o => o.Date == original || o.Date == day);
                // The name lives on the main hours' override; channel overrides go with it by date.
                schedule.Overrides.Add(new ScheduleOverride(day, mainDay, name));
                continue;
            }

            if (schedule.Channels is not { Count: > 0 }) continue;

            if (!canEditChannels)
            {
                // Not this user's to change: keep the channel's own hours that day, moved with the date.
                var kept = schedule.Overrides.Where(o => o.Date == original).ToList();
                schedule.Overrides.RemoveAll(o => o.Date == original);
                schedule.Overrides.AddRange(kept.Select(o => o with { Date = day }));
                continue;
            }

            schedule.Overrides.RemoveAll(o => o.Date == original || o.Date == day);
            if (!mainDay.IsClosed &&
                dto.Channels.FirstOrDefault(c => schedule.Channels.Contains(c.Channel)) is { } choice &&
                ChannelDay(choice, mainDay) is { } channelDay)
            {
                schedule.Overrides.Add(new ScheduleOverride(day, channelDay));
            }
        }

        foreach (var schedule in hours.Set.Schedules)
            schedule.Overrides.Sort((a, b) => a.Date.CompareTo(b.Date));

        if (!await SaveSchedulesAsync(hours.Set.Schedules))
            return await HolidaysViewAsync(hours, dto);

        TempData[SavedMessageKey] = $"Hours for {HoursText.Holiday(name, day, Culture)} saved.";
        return RedirectToAction(nameof(Holidays));
    }

    /// <summary>Removes a holiday, so the date goes back to the usual hours.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveHoliday(DateOnly date)
    {
        var hours = await LoadAsync();
        var canEditChannels = await permissions.HasAsync(GeneralPermissions.ManageChannelSchedules);

        var name = hours.Main?.Overrides.LastOrDefault(o => o.Date == date)?.Name;
        foreach (var schedule in hours.Set.Schedules)
            if (schedule.Channels is null || canEditChannels)
                schedule.Overrides.RemoveAll(o => o.Date == date);

        if (!await SaveSchedulesAsync(hours.Set.Schedules))
            return await HolidaysViewAsync(hours, posted: null);

        TempData[SavedMessageKey] = $"{HoursText.Holiday(name, date, Culture)} now has the usual hours.";
        return RedirectToAction(nameof(Holidays));
    }

    /// <summary>A channel's stored hours for a holiday, or <c>null</c> to keep its usual hours.</summary>
    private static ScheduleDay? ChannelDay(HolidayChannelDto choice, ScheduleDay mainDay) => choice.Mode switch
    {
        HolidayChannelMode.Same => mainDay,
        HolidayChannelMode.Closed => new ScheduleDay(default, default),
        HolidayChannelMode.Custom when choice is { Start: { } s, End: { } e } => new ScheduleDay(s, e),
        _ => null,
    };

    /// <summary>Everything the Holidays tab shows.</summary>
    /// <param name="Rows">Upcoming holidays, soonest first.</param>
    /// <param name="ChannelSchedules">Each channel schedule's key and name, for the dialog's channel choices.</param>
    /// <param name="New">The add dialog's starting values.</param>
    /// <param name="CanEditChannels">Whether the user can set channel hours on a holiday.</param>
    /// <param name="Posted">The form that failed validation, shown again in its dialog with its errors.</param>
    /// <param name="Today">The current business day, the earliest date that can be chosen.</param>
    /// <param name="HasMain">Whether main hours exist; holidays need them.</param>
    public sealed record HolidaysPage(
        IReadOnlyList<HolidayRow> Rows,
        IReadOnlyList<(string Key, string Name)> ChannelSchedules,
        HolidayDto New,
        bool CanEditChannels,
        HolidayDto? Posted,
        DateOnly Today,
        bool HasMain);

    /// <summary>One holiday in the list.</summary>
    /// <param name="Date">The date.</param>
    /// <param name="Name">Its name, or <c>null</c> when it has none.</param>
    /// <param name="Main">The main hours that day: "Closed", the times, or "Usual hours".</param>
    /// <param name="Channels">Each channel with its own hours that day, by name.</param>
    /// <param name="Edit">Its edit dialog's starting values.</param>
    public sealed record HolidayRow(
        DateOnly Date,
        string? Name,
        string Main,
        IReadOnlyList<(string Name, string Hours)> Channels,
        HolidayDto Edit);

    private async Task<IActionResult> HolidaysViewAsync(StoredHours hours, HolidayDto? posted)
    {
        var channelSchedules = hours.Set.Schedules
            .Where(s => s.Channels is { Count: > 0 })
            .Select(s => (Schedule: s, Key: s.Channels!.Order(StringComparer.Ordinal).First()))
            .ToList();

        var dates = hours.Set.Schedules
            .SelectMany(s => s.Overrides)
            .Select(o => o.Date)
            .Where(d => d >= hours.Today)
            .Distinct()
            .Order();

        var rows = new List<HolidayRow>();
        foreach (var date in dates)
        {
            var mainOverride = hours.Main?.Overrides.LastOrDefault(o => o.Date == date);
            var main = mainOverride?.Day;
            var mainDay = main ?? hours.Main?.GetDay(date) ?? new ScheduleDay(default, default);

            var edit = new HolidayDto
            {
                OriginalDate = date,
                Date = date,
                Name = mainOverride?.Name,
                Open = !mainDay.IsClosed,
                Start = mainDay.IsClosed ? null : mainDay.Start,
                End = mainDay.IsClosed ? null : mainDay.End,
            };

            var shown = new List<(string, string)>();
            foreach (var (schedule, key) in channelSchedules)
            {
                var own = schedule.Overrides.LastOrDefault(o => o.Date == date)?.Day;
                var mode = own switch
                {
                    null => HolidayChannelMode.Usual,
                    { IsClosed: true } => HolidayChannelMode.Closed,
                    _ when own == mainDay => HolidayChannelMode.Same,
                    _ => HolidayChannelMode.Custom,
                };
                edit.Channels.Add(new HolidayChannelDto
                {
                    Channel = key,
                    Mode = mode,
                    Start = mode == HolidayChannelMode.Custom ? own!.Start : null,
                    End = mode == HolidayChannelMode.Custom ? own!.End : null,
                });
                if (own is not null && !mainDay.IsClosed)
                    shown.Add((schedule.Name, HoursText.Range(own, Culture)));
            }

            rows.Add(new HolidayRow(date, mainOverride?.Name, main is null ? "Usual hours" : HoursText.Range(main, Culture), shown, edit));
        }

        var fresh = new HolidayDto { Open = false };
        foreach (var (_, key) in channelSchedules)
            fresh.Channels.Add(new HolidayChannelDto { Channel = key, Mode = HolidayChannelMode.Usual });

        ViewData[TabKey] = "holidays";
        return View(nameof(Holidays), new HolidaysPage(
            rows,
            channelSchedules.Select(c => (c.Key, c.Schedule.Name)).ToList(),
            fresh,
            await permissions.HasAsync(GeneralPermissions.ManageChannelSchedules),
            posted,
            hours.Today,
            hours.Main is not null));
    }

    // ---- Shared --------------------------------------------------------------------------------------------------

    /// <summary>What's stored, read once per request.</summary>
    /// <param name="Set">Every schedule.</param>
    /// <param name="Main">The main schedule, or <c>null</c> when none is saved (ordering is closed).</param>
    /// <param name="MainIndex">Its position in <paramref name="Set"/>.</param>
    /// <param name="EndOfDay">When the business day ends.</param>
    /// <param name="TimeZoneId">The site's time zone.</param>
    /// <param name="Today">The current business day.</param>
    public sealed record StoredHours(
        ScheduleSet Set,
        Schedule? Main,
        int? MainIndex,
        TimeOnly EndOfDay,
        string TimeZoneId,
        DateOnly Today);

    private async Task<StoredHours> LoadAsync()
    {
        ScheduleSet set;
        try
        {
            set = await config.GetConfigurationAsync<ScheduleSet>(OrderingConfigKeys.Schedules) ?? new ScheduleSet();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Hours: couldn't read {Key}. Showing no hours.", OrderingConfigKeys.Schedules);
            set = new ScheduleSet();
        }

        var endOfDay = OrderingConfigKeys.DefaultEndOfDay;
        try
        {
            endOfDay = await config.GetConfigurationAsync(OrderingConfigKeys.EndOfDay, OrderingConfigKeys.DefaultEndOfDay);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Hours: couldn't read {Key}. Using midnight.", OrderingConfigKeys.EndOfDay);
        }

        var zoneId = await time.GetLocalTimezoneId();
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var found) ? found : TimeZoneInfo.Utc;
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone);
        var today = DateOnly.FromDateTime(local.DateTime - endOfDay.ToTimeSpan());

        var mainIndex = set.Schedules.FindIndex(s => s.Channels is null);
        return new StoredHours(set, mainIndex < 0 ? null : set.Schedules[mainIndex], mainIndex < 0 ? null : mainIndex,
            endOfDay, zone.Id, today);
    }

    /// <summary>Writes the schedules. A locked key adds a form error and returns <c>false</c>.</summary>
    private async Task<bool> SaveSchedulesAsync(List<Schedule> schedules)
    {
        if (await config.SetConfigurationAsync(OrderingConfigKeys.Schedules, new ScheduleSet { Schedules = schedules },
                Options()) is not null)
            return true;

        ModelState.AddModelError(string.Empty, "The hours are locked by the system administrator and weren't changed.");
        return false;
    }

    private IConfigurationStore.SetConfigOptions Options() =>
        new(ActorId: User.FindFirstValue(ClaimTypes.NameIdentifier), Reason: "Hours settings");

    /// <summary>The nightly jobs read the time zone and end of day when scheduled, so schedule them again.</summary>
    private async Task<bool> RescheduleNightlyJobsAsync()
    {
        var result = await jobSchedule.RebuildAsync();
        if (!result.Succeeded)
            logger.LogWarning("Hours: rescheduling the nightly jobs failed: {Result}", result);
        return result.Succeeded;
    }
}
