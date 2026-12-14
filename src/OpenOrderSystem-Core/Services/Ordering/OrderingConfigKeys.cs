using OpenOrderSystem.Core.Services.Config.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering;

/// <summary>
/// Configuration store keys and defaults used by the ordering services.
/// </summary>
public static class OrderingConfigKeys
{
    /// <summary>
    /// The site's opening hours: a <see cref="Timekeeping.Scheduling.ScheduleSet"/>. No default; ordering is closed
    /// until a schedule applies.
    /// </summary>
    public const string Schedules = "site:schedules";

    /// <summary>
    /// Days to keep a schedule override after its date before the end-of-day job prunes it. Reports read overrides
    /// for their period, so a pruned one changes a re-run of that period's report. Zero or less keeps only the day
    /// just closed.
    /// </summary>
    public const string OverrideRetentionDays = "site:schedules.overrideRetentionDays";
    public const int DefaultOverrideRetentionDays = 90;

    /// <summary>Manual switch that stops all ordering when <see langword="false"/>.</summary>
    public const string AcceptingOrders = "site:ordering.acceptingOrders";
    public const bool DefaultAcceptingOrders = true;

    /// <summary>Maximum orders per slot (x).</summary>
    public const string SlotsPerPeriod = "site:ordering.slots.perPeriod";
    public const int DefaultSlotsPerPeriod = 4;

    /// <summary>Slot length in minutes (y).</summary>
    public const string SlotPeriodMinutes = "site:ordering.slots.periodMinutes";
    public const int DefaultSlotPeriodMinutes = 15;

    /// <summary>Minimum minutes between placement and pickup (z). Also how early a queued order is promoted.</summary>
    public const string LeadMinutes = "site:ordering.slots.leadMinutes";
    public const int DefaultLeadMinutes = 20;

    /// <summary>Minutes a slot hold lasts before it expires.</summary>
    public const string HoldMinutes = "site:ordering.slots.holdMinutes";
    public const int DefaultHoldMinutes = 10;

    /// <summary>
    /// Seconds between runs of the ordering job, which promotes queued orders and auto-advances orders. Each run
    /// also moves every order due before the next run, so orders move up to this long early. Read when the job is
    /// scheduled, so a change takes effect on the next schedule rebuild. Zero or less means the default.
    /// </summary>
    public const string TickIntervalSeconds = "oos:order_advance_interval_seconds";
    public const int DefaultTickIntervalSeconds = 20;

    /// <summary>
    /// The ordering job's run interval: <see cref="TickIntervalSeconds"/>, or its default when unset or not above zero.
    /// </summary>
    public static async Task<TimeSpan> GetTickIntervalAsync(IConfigurationStore config)
    {
        var seconds = await config.GetConfigurationAsync(TickIntervalSeconds, DefaultTickIntervalSeconds);
        return TimeSpan.FromSeconds(seconds > 0 ? seconds : DefaultTickIntervalSeconds);
    }

    /// <summary>Local time at which the business day rolls over (a <see cref="TimeOnly"/>).</summary>
    public const string EndOfDay = "site:ordering.endOfDay";
    public static readonly TimeOnly DefaultEndOfDay = TimeOnly.MinValue;

    /// <summary>
    /// Business day zero (a <see cref="DateOnly"/>): the site's first business day, which order numbers count days
    /// from. Initial setup should write it once, locked, as the day the site was set up. It must never change once an
    /// order exists, or every stored order number would mean a different day. Until it's set,
    /// <see cref="DefaultBusinessDayZero"/> is used.
    /// </summary>
    public const string BusinessDayZero = "site:ordering.businessDayZero";
    public static readonly DateOnly DefaultBusinessDayZero = new(2026, 1, 1);

    /// <summary>Base64 key for the confirmation number scramble. Generated and locked on first use.</summary>
    public const string ConfirmationKey = "site:ordering.confirmation.key";
}
