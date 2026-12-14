namespace OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

/// <summary>
/// Every schedule for the site, stored as one value under <see cref="OrderingConfigKeys.Schedules"/>.
/// </summary>
/// <remarks>
/// <para>
/// Most sites have one schedule with no <see cref="Schedule.Channels"/>: the site schedule, which is the business
/// hours. A channel with different hours, such as online ordering that stops before close, gets a schedule that
/// lists it. See <see cref="Resolve"/>.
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
    /// Removes every override dated before <paramref name="cutoff"/>, from every schedule.
    /// </summary>
    /// <param name="cutoff">The earliest date kept.</param>
    /// <returns>How many overrides were removed.</returns>
    public int PruneOverrides(DateOnly cutoff) =>
        Schedules.Sum(s => s.Overrides.RemoveAll(o => o.Date < cutoff));
}
