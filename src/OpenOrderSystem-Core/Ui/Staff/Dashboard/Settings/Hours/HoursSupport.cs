// OpenOrderSystem.Core/Ui/Staff/Dashboard/Settings/Hours/HoursSupport.cs

using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using OpenOrderSystem.Core.Services.Ordering.Channels;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.Hours;

/// <summary>Hours as people read them: "Mon – Fri", "9:00 AM – 5:00 PM", "Closed".</summary>
public static class HoursText
{
    /// <summary>The weekdays in the order this culture starts the week.</summary>
    public static IReadOnlyList<DayOfWeek> WeekOrder(CultureInfo culture)
    {
        var first = (int)culture.DateTimeFormat.FirstDayOfWeek;
        return Enumerable.Range(0, 7).Select(i => (DayOfWeek)((first + i) % 7)).ToList();
    }

    public static string Time(TimeOnly time, CultureInfo culture) => time.ToString("t", culture);

    /// <summary>"9:00 AM – 5:00 PM", or "Closed".</summary>
    public static string Range(ScheduleDay day, CultureInfo culture) =>
        day.IsClosed ? "Closed" : $"{Time(day.Start, culture)} – {Time(day.End, culture)}";

    /// <summary>A long date: "Thursday, December 25, 2026".</summary>
    public static string Date(DateOnly date, CultureInfo culture) => date.ToString("D", culture);

    /// <summary>A holiday in a sentence: "Christmas (Friday, December 25, 2026)", or just the date without a name.</summary>
    public static string Holiday(string? name, DateOnly date, CultureInfo culture) =>
        name is null ? Date(date, culture) : $"{name} ({Date(date, culture)})";

    /// <summary>
    /// A week in a few lines, with runs of days that share hours grouped: "Mon – Fri: 9:00 AM – 5:00 PM",
    /// "Sat, Sun: Closed". A week with the same hours every day is one line, "Every day".
    /// </summary>
    public static IReadOnlyList<(string Days, string Hours)> Week(IReadOnlyDictionary<DayOfWeek, ScheduleDay> days,
        CultureInfo culture)
    {
        var order = WeekOrder(culture);
        ScheduleDay DayOf(DayOfWeek d) => days.GetValueOrDefault(d) is { IsClosed: false } open ? open : new ScheduleDay(default, default);

        var runs = new List<List<DayOfWeek>>();
        foreach (var day in order)
        {
            if (runs.Count > 0 && DayOf(runs[^1][0]) == DayOf(day)) runs[^1].Add(day);
            else runs.Add([day]);
        }

        if (runs.Count == 1)
            return [("Every day", Range(DayOf(order[0]), culture))];

        return runs.Select(run => (RunName(run, culture), Range(DayOf(run[0]), culture))).ToList();
    }

    /// <summary>Some days of the week, with runs of days in a row grouped: "Mon – Sat", "Mon, Wed – Fri".</summary>
    public static string Days(IEnumerable<DayOfWeek> days, CultureInfo culture)
    {
        var chosen = days.ToHashSet();
        var runs = new List<List<DayOfWeek>>();
        var inRun = false;
        foreach (var day in WeekOrder(culture))
        {
            if (!chosen.Contains(day)) inRun = false;
            else if (inRun) runs[^1].Add(day);
            else { runs.Add([day]); inRun = true; }
        }

        return string.Join(", ", runs.Select(run => RunName(run, culture)));
    }

    // One day, two as a pair ("Sat, Sun"), or more as a range ("Mon – Fri").
    private static string RunName(List<DayOfWeek> run, CultureInfo culture)
    {
        string Name(DayOfWeek d) => culture.DateTimeFormat.GetAbbreviatedDayName(d);
        return run.Count switch
        {
            1 => Name(run[0]),
            2 => $"{Name(run[0])}, {Name(run[1])}",
            _ => $"{Name(run[0])} – {Name(run[^1])}",
        };
    }

    /// <summary>The name to show for a channel key: its catalog name, or the key itself when it isn't listed.</summary>
    public static string ChannelName(string key, IOrderChannelCatalog channels) => channels.Find(key)?.Name ?? key;
}

/// <summary>The rules every hours form shares.</summary>
public static class HoursRules
{
    /// <summary>
    /// An open day needs both times, and must close after it opens within the business day. Errors go under
    /// <paramref name="prefix"/> (<c>Days[1]</c> gives <c>Days[1].End</c>; an empty prefix gives <c>End</c>).
    /// <paramref name="pastMidnight"/> says how to stay open past midnight from where the form is.
    /// </summary>
    public static void ValidateTimes(ModelStateDictionary modelState, bool open, TimeOnly? start, TimeOnly? end,
        string prefix, TimeOnly endOfDay, CultureInfo culture, string pastMidnight = PastMidnightElsewhere)
    {
        if (!open) return;

        string Key(string field) => prefix.Length == 0 ? field : $"{prefix}.{field}";

        if (start is null) modelState.AddModelError(Key("Start"), "Enter an opening time.");
        if (end is null) modelState.AddModelError(Key("End"), "Enter a closing time.");
        if (start is not { } s || end is not { } e) return;

        if (s == e)
            modelState.AddModelError(Key("End"), "Opening and closing times are the same. To close, switch it off.");
        else if (new ScheduleDay(s, e).GetWindow(endOfDay) is null)
            modelState.AddModelError(Key("End"),
                $"Closes before it opens. Your business day ends at {HoursText.Time(endOfDay, culture)}, so hours " +
                $"can't run past it. {pastMidnight}");
    }

    /// <summary>How to stay open past midnight, from the Channel hours and Holidays tabs.</summary>
    public const string PastMidnightElsewhere =
        "To stay open past midnight, change when the business day ends, on the General tab.";

    /// <summary>How to stay open past midnight, from the General tab, where that setting is.</summary>
    public const string PastMidnightHere = "To stay open past midnight, pick a later time for the business day to end.";

    /// <summary>
    /// The saved hours that would stop working with a different end of day: weekly hours and upcoming holidays whose
    /// closing time would fall in the next business day, one entry per schedule ("Online ordering (Mon – Sat)"). The
    /// main schedule's weekly hours are left out, since the General form replaces them.
    /// </summary>
    public static List<string> BrokenByEndOfDay(ScheduleSet set, TimeOnly endOfDay, DateOnly today,
        IOrderChannelCatalog channels, CultureInfo culture)
    {
        var broken = new List<string>();
        var main = set.Resolve(null);

        foreach (var schedule in set.Schedules)
        {
            var name = schedule.Channels is null
                ? "Main hours"
                : string.Join(", ", schedule.Channels.Select(c => HoursText.ChannelName(c, channels)));

            bool Breaks(ScheduleDay day) => !day.IsClosed && day.GetWindow(endOfDay) is null;
            var parts = new List<string>();

            if (!ReferenceEquals(schedule, main))
            {
                var days = schedule.Days.Where(d => Breaks(d.Value)).Select(d => d.Key).ToList();
                if (days.Count > 0) parts.Add(HoursText.Days(days, culture));
            }

            parts.AddRange(schedule.Overrides.Where(o => o.Date >= today && Breaks(o.Day))
                .OrderBy(o => o.Date).Select(o => HoursText.Date(o.Date, culture)));

            // Dates have commas of their own, so the parts are kept apart with semicolons.
            if (parts.Count > 0) broken.Add($"{name} ({string.Join("; ", parts)})");
        }

        return broken;
    }
}
