using System.Text.Json.Serialization;

namespace OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

/// <summary>
/// A named set of opening hours: the hours for each weekday, plus overrides for particular dates such as holidays
/// or shortened days.
/// </summary>
/// <remarks>
/// <para>
/// Days are business days, not calendar dates. A business day runs from the end of day to the next end of day, so
/// with a 02:00 end of day, 01:30 Tuesday still belongs to Monday. See <see cref="GetToday"/>.
/// </para>
/// <para>
/// To find the hours for a day, use <see cref="GetDay"/> rather than reading <see cref="Days"/> directly. It applies
/// <see cref="Overrides"/> first.
/// </para>
/// </remarks>
public class Schedule
{
    /// <summary>The schedule's display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>A description of what the schedule is for, for people managing it.</summary>
    public string Description { get; init; } = string.Empty;

    private readonly HashSet<string>? _channels;

    /// <summary>
    /// The order channels the schedule applies to, or <see langword="null"/> when it applies to every channel.
    /// Compared ignoring case: a set given here, including one read from JSON, is copied into one that does.
    /// </summary>
    public HashSet<string>? Channels
    {
        get => _channels;
        init => _channels = value is null ? null : new HashSet<string>(value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The usual hours for each weekday. A weekday that is missing is closed. Every day is closed by default.
    /// </summary>
    public IReadOnlyDictionary<DayOfWeek, ScheduleDay> Days { get; init; } = new Dictionary<DayOfWeek, ScheduleDay>
    {
        { DayOfWeek.Sunday, new ScheduleDay(default, default) },
        { DayOfWeek.Monday, new ScheduleDay(default, default) },
        { DayOfWeek.Tuesday, new ScheduleDay(default, default) },
        { DayOfWeek.Wednesday, new ScheduleDay(default, default) },
        { DayOfWeek.Thursday, new ScheduleDay(default, default) },
        { DayOfWeek.Friday, new ScheduleDay(default, default) },
        { DayOfWeek.Saturday, new ScheduleDay(default, default) }
    };

    /// <summary>
    /// Dates whose hours replace their weekday's in <see cref="Days"/>: shortened or extended hours, or closed all
    /// day. When a date has more than one, the last one wins.
    /// </summary>
    public List<ScheduleOverride> Overrides { get; init; } = new List<ScheduleOverride>();

    /// <summary>
    /// The hours for the current business day: the local date, shifted back by <paramref name="endOfDay"/>
    /// (with a 02:00 end of day, 01:30 Tuesday is still Monday).
    /// </summary>
    /// <param name="timeZone">The site's local time zone.</param>
    /// <param name="endOfDay">Local time the business day rolls over.</param>
    /// <param name="now">The instant to use instead of the current time, for tests.</param>
    /// <returns>The hours, from <see cref="GetDay"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="timeZone"/> is <see langword="null"/>.</exception>
    public ScheduleDay GetToday(TimeZoneInfo timeZone, TimeOnly endOfDay = default, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        var local = TimeZoneInfo.ConvertTime(now ?? DateTimeOffset.UtcNow, timeZone);
        var businessDay = DateOnly.FromDateTime(local.DateTime - endOfDay.ToTimeSpan());
        return GetDay(businessDay);
    }

    /// <summary>
    /// The hours for a business day: its override if it has one, otherwise its weekday's hours.
    /// </summary>
    /// <remarks>When a date has more than one override, the last one in <see cref="Overrides"/> wins.</remarks>
    /// <param name="businessDay">The business day.</param>
    /// <returns>The hours, closed when the weekday has no entry.</returns>
    public ScheduleDay GetDay(DateOnly businessDay)
    {
        var overridden = Overrides.LastOrDefault(o => o.Date == businessDay);
        if (overridden is not null)
            return overridden.Day;

        return Days.TryGetValue(businessDay.DayOfWeek, out var day) ? day : new ScheduleDay(default, default);
    }
}

/// <summary>
/// The hours a business day is open, in local time. A day whose <see cref="Start"/> equals its <see cref="End"/> is
/// closed.
/// </summary>
/// <remarks>
/// <para>
/// Both times are read in business-day order, which starts at the end of day. With a 02:00 end of day, 11:00 to
/// 01:30 opens at 11:00 and closes at 01:30 the next calendar morning, because 01:30 comes before 02:00.
/// </para>
/// <para>
/// A day whose <see cref="End"/> doesn't come after its <see cref="Start"/> in that order is treated as closed by
/// <see cref="GetWindow"/>. With the default midnight end of day, 11:00 to 01:30 is closed: 01:30 belongs to the
/// next business day.
/// </para>
/// </remarks>
/// <param name="Start">Local time the day opens.</param>
/// <param name="End">Local time the day closes, not included.</param>
public record ScheduleDay(TimeOnly Start, TimeOnly End)
{
    private static readonly TimeSpan FULL_DAY = TimeSpan.FromDays(1);

    /// <summary>Whether the day is closed: <see cref="Start"/> equals <see cref="End"/>.</summary>
    [JsonIgnore]
    public bool IsClosed => Start == End;

    /// <summary>
    /// When the day opens and closes, as time since the business day began at <paramref name="endOfDay"/>.
    /// </summary>
    /// <param name="endOfDay">Local time the business day rolls over.</param>
    /// <returns>
    /// The open and close offsets, close not included, or <see langword="null"/> when the day is closed or its
    /// <see cref="End"/> doesn't come after its <see cref="Start"/> in business-day order.
    /// </returns>
    public (TimeSpan Open, TimeSpan Close)? GetWindow(TimeOnly endOfDay)
    {
        if (IsClosed)
            return null;

        var open = OffsetFrom(endOfDay, Start);
        var close = OffsetFrom(endOfDay, End);
        if (close == TimeSpan.Zero)
            close = FULL_DAY; // Closing right at end of day.

        return close > open ? (open, close) : null;
    }

    private static TimeSpan OffsetFrom(TimeOnly endOfDay, TimeOnly time)
    {
        var offset = time.ToTimeSpan() - endOfDay.ToTimeSpan();
        return offset < TimeSpan.Zero ? offset + FULL_DAY : offset;
    }
}

/// <summary>
/// A business day whose hours replace its weekday's usual hours in a <see cref="Schedule"/>.
/// </summary>
/// <param name="Date">The business day it applies to.</param>
/// <param name="Day">The hours that day: shortened or extended, or closed when <see cref="ScheduleDay.IsClosed"/>.</param>
/// <param name="Name">
/// What the day is, for people managing hours ("Christmas"), or <see langword="null"/> when it has no name. It doesn't
/// change the hours. Overrides saved before it existed read as <see langword="null"/>.
/// </param>
public record ScheduleOverride(DateOnly Date, ScheduleDay Day, string? Name = null);
