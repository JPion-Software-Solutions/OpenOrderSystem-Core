using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.OrderNumbers;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

namespace OpenOrderSystem.Core.Services.Ordering;

/// <summary>
/// A point-in-time read of every ordering setting, plus the business-day and local-time math built on them.
/// Load once per operation so a single operation sees consistent values.
/// </summary>
internal sealed record OrderingSettings(
    TimeZoneInfo TimeZone,
    ScheduleSet Schedules,
    bool AcceptingOrders,
    int SlotsPerPeriod,
    int SlotPeriodMinutes,
    int LeadMinutes,
    int HoldMinutes,
    TimeOnly EndOfDay,
    OrderNumbering Numbering)
{
    public TimeSpan LeadTime => TimeSpan.FromMinutes(LeadMinutes);

    public static async Task<OrderingSettings> LoadAsync(IConfigurationStore config, ITimeNormalizationService time)
    {
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(await time.GetLocalTimezoneId());
        return new OrderingSettings(
            timeZone,
            await config.GetConfigurationAsync<ScheduleSet>(OrderingConfigKeys.Schedules) ?? new ScheduleSet(),
            await config.GetConfigurationAsync(OrderingConfigKeys.AcceptingOrders, OrderingConfigKeys.DefaultAcceptingOrders),
            await config.GetConfigurationAsync(OrderingConfigKeys.SlotsPerPeriod, OrderingConfigKeys.DefaultSlotsPerPeriod),
            await config.GetConfigurationAsync(OrderingConfigKeys.SlotPeriodMinutes, OrderingConfigKeys.DefaultSlotPeriodMinutes),
            await config.GetConfigurationAsync(OrderingConfigKeys.LeadMinutes, OrderingConfigKeys.DefaultLeadMinutes),
            await config.GetConfigurationAsync(OrderingConfigKeys.HoldMinutes, OrderingConfigKeys.DefaultHoldMinutes),
            await config.GetConfigurationAsync(OrderingConfigKeys.EndOfDay, OrderingConfigKeys.DefaultEndOfDay),
            await OrderNumbering.LoadAsync(config));
    }

    /// <summary>
    /// The business day an instant belongs to: its local date, shifted back by <see cref="EndOfDay"/>
    /// (with a 03:00 end of day, 01:00 Tuesday still belongs to Monday).
    /// </summary>
    public DateOnly BusinessDayOf(DateTimeOffset instant) => DateOnly.FromDateTime(ShiftedLocal(instant));

    /// <summary>
    /// How far into its business day an instant is, by the local clock: 0 at <see cref="EndOfDay"/>.
    /// </summary>
    public TimeSpan BusinessTimeOf(DateTimeOffset instant) => ShiftedLocal(instant).TimeOfDay;

    /// <summary>
    /// The hours a channel is open on a business day, as time since the day began at <see cref="EndOfDay"/>. A
    /// channel's own schedule only narrows the site schedule's hours (see <see cref="ScheduleSet.GetWindow"/>).
    /// </summary>
    /// <param name="businessDay">The business day.</param>
    /// <param name="channel">The channel, such as an order origin, or <see langword="null"/> for the site schedule.</param>
    /// <returns>The open and close offsets, close not included, or <see langword="null"/> when closed or no schedule applies.</returns>
    public (TimeSpan Open, TimeSpan Close)? WindowFor(DateOnly businessDay, string? channel) =>
        Schedules.GetWindow(businessDay, channel, EndOfDay);

    /// <summary>
    /// Converts a time into a business day to an instant, or <see langword="null"/> if that local time doesn't exist
    /// (skipped by a daylight-saving transition).
    /// </summary>
    /// <param name="businessDay">The business day.</param>
    /// <param name="offset">Time since the day began at <see cref="EndOfDay"/>.</param>
    public DateTimeOffset? BusinessToInstant(DateOnly businessDay, TimeSpan offset) =>
        LocalToInstant(businessDay.ToDateTime(EndOfDay, DateTimeKind.Unspecified) + offset);

    private DateTimeOffset? LocalToInstant(DateTime local)
    {
        if (TimeZone.IsInvalidTime(local))
            return null;
        return new DateTimeOffset(local, TimeZone.GetUtcOffset(local)).ToUniversalTime();
    }

    private DateTime ShiftedLocal(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, TimeZone).DateTime - EndOfDay.ToTimeSpan();
}
