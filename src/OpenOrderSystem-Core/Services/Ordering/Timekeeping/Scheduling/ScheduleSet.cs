namespace OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

/// <summary>
/// Every schedule for the site, stored as one value under <see cref="OrderingConfigKeys.Schedules"/>.
/// </summary>
/// <remarks>
/// <para>
/// Most sites have one schedule with no <see cref="Schedule.Channels"/>: the site schedule, which is the business
/// hours. A channel with different hours, such as online ordering that stops before close, gets a schedule that
/// lists it. A channel's hours never reach outside the site schedule's: see <see cref="GetWindow"/>.
/// </para>
/// <para>
/// Nothing here rejects duplicates. Two schedules for the same channel, or two site schedules, are allowed; the
/// first in <see cref="Schedules"/> wins.
/// </para>
/// </remarks>
public sealed record ScheduleSet
{
    /// <summary>The shape written by this version of the code.</summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// The shape the stored value was written in, so a later change to it can be detected and upgraded on read.
    /// </summary>
    public int Version { get; init; } = CurrentVersion;

    /// <summary>The schedules, in the order they are resolved.</summary>
    public List<Schedule> Schedules { get; init; } = [];

    /// <summary>
    /// The schedule for a channel: the first that lists it, otherwise the first site schedule (one with no
    /// <see cref="Schedule.Channels"/>).
    /// </summary>
    /// <param name="channel">The channel, such as an order origin, compared ignoring case. <see langword="null"/> for the site schedule.</param>
    /// <returns>The schedule, or <see langword="null"/> when none applies, which means always closed.</returns>
    public Schedule? Resolve(string? channel)
    {
        if (channel is not null)
        {
            var specific = Schedules.FirstOrDefault(s => s.Channels?.Contains(channel) == true);
            if (specific is not null)
                return specific;
        }

        return Schedules.FirstOrDefault(s => s.Channels is null);
    }

    /// <summary>
    /// When a channel takes orders on a business day: its own schedule's hours, but only while the site schedule is
    /// open too. A channel can close earlier or open later than the store, never the other way round, so closing the
    /// store for a holiday closes every channel with it.
    /// </summary>
    /// <param name="businessDay">The business day.</param>
    /// <param name="channel">The channel, compared ignoring case, or <see langword="null"/> for the site schedule.</param>
    /// <param name="endOfDay">Local time the business day rolls over.</param>
    /// <returns>
    /// The open and close offsets from the start of the business day, close not included, or <see langword="null"/>
    /// when closed: the site schedule is closed or missing, the channel's schedule is closed, or the two don't overlap.
    /// </returns>
    public (TimeSpan Open, TimeSpan Close)? GetWindow(DateOnly businessDay, string? channel, TimeOnly endOfDay)
    {
        if (Resolve(null)?.GetDay(businessDay).GetWindow(endOfDay) is not { } site)
            return null;

        var own = channel is null ? null : Schedules.FirstOrDefault(s => s.Channels?.Contains(channel) == true);
        if (own is null)
            return site;

        if (own.GetDay(businessDay).GetWindow(endOfDay) is not { } window)
            return null;

        var open = window.Open > site.Open ? window.Open : site.Open;
        var close = window.Close < site.Close ? window.Close : site.Close;
        return close > open ? (open, close) : null;
    }

    /// <summary>
    /// Removes every override dated before <paramref name="cutoff"/>, from every schedule.
    /// </summary>
    /// <param name="cutoff">The earliest date kept.</param>
    /// <returns>How many overrides were removed.</returns>
    public int PruneOverrides(DateOnly cutoff) =>
        Schedules.Sum(s => s.Overrides.RemoveAll(o => o.Date < cutoff));
}
