using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Ordering.OrderNumbers;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// Sales by the store-local hour the order was placed, across the site's business hours, with an out-of-hours group
/// only when some orders fall outside them.
/// </summary>
/// <remarks>
/// <para>
/// Business hours always come from the site schedule (the one with no channels), whatever channel an order came
/// from. Each business day in the period uses its own hours, overrides included. The hours listed are every clock
/// hour open on any of those days, in business-day order, so with hours of 11:00 to 01:30 and a 02:00 end of day, 00
/// and 01 come after 23.
/// </para>
/// <para>
/// An order is in hours when its placement time is within its business day's open and close times exactly, so an
/// order at 21:45 on a day closing at 21:30 is out of hours even though hour 21 is listed. The business day is the
/// one in its order number. With no site schedule every day is closed, so every order is out of hours.
/// </para>
/// <para>
/// The hour is that of the placement time, not the pickup time slot. Over several days, the same hour of each day
/// is added together.
/// </para>
/// </remarks>
[ReportSection(KeyName)]
public sealed class SalesByHourSection : OrderReportSection<SalesByHour>
{
    private static readonly TimeSpan ONE_HOUR = TimeSpan.FromHours(1);
    private static readonly TimeSpan FULL_DAY = TimeSpan.FromDays(1);

    /// <summary>The section's key.</summary>
    public const string KeyName = "sales.by-hour";

    /// <summary>The key to read the section from a report with.</summary>
    public static readonly ReportKey<SalesByHour> ReportKey = new(KeyName);

    /// <summary>Creates the section.</summary>
    public SalesByHourSection() : base(ReportKey) { }

    /// <inheritdoc/>
    public override OrderReportNeeds Needs =>
        OrderReportNeeds.LineItems | OrderReportNeeds.LocalTimeZone | OrderReportNeeds.Schedule;

    /// <inheritdoc/>
    public override SalesByHour Build(OrderReportContext context)
    {
        var timeZone = context.LocalTimeZone;
        var schedule = context.SiteSchedule;
        var endOfDay = context.EndOfDay.ToTimeSpan();

        // Where each clock hour falls in the business day, for ordering, measured from the hour's last moment so the
        // hour holding end of day comes first even when end of day isn't on the hour.
        long Position(int hour)
        {
            var ticks = ((hour + 1) * ONE_HOUR - endOfDay).Ticks - 1;
            return (ticks % FULL_DAY.Ticks + FULL_DAY.Ticks) % FULL_DAY.Ticks;
        }

        var hours = new HashSet<int>();
        for (var day = context.Period.FirstDay; day <= context.Period.LastDay; day = day.AddDays(1))
        {
            if (schedule?.GetDay(day).GetWindow(context.EndOfDay) is not { } window)
                continue;

            // Start at the top of the clock hour holding the opening time, then step an hour at a time.
            var residue = TimeSpan.FromTicks((endOfDay + window.Open).Ticks % ONE_HOUR.Ticks);
            for (var t = window.Open - residue; t < window.Close; t += ONE_HOUR)
                hours.Add((int)((endOfDay + t).Ticks % FULL_DAY.Ticks / ONE_HOUR.Ticks));
        }

        var inHours = new List<(OrderHeader Order, int Hour)>();
        var outOfHours = new List<OrderHeader>();
        foreach (var order in context.Sales)
        {
            var local = TimeZoneInfo.ConvertTime(order.OrderDate, timeZone);
            var businessDay = OrderNumber.BusinessDayOf(order.OrderNumber);
            var offset = local.DateTime - businessDay.ToDateTime(context.EndOfDay);
            var window = schedule?.GetDay(businessDay).GetWindow(context.EndOfDay);

            if (window is { } w && offset >= w.Open && offset < w.Close)
                inHours.Add((order, local.Hour));
            else
                outOfHours.Add(order);
        }

        var byHour = inHours.ToLookup(x => x.Hour, x => x.Order);
        return new SalesByHour(
            hours.OrderBy(Position).Select(h => new HourlySales(h, context.Figures(byHour[h]))).ToList(),
            outOfHours.Count > 0 ? context.Figures(outOfHours) : null);
    }
}

/// <summary>Adds <see cref="SalesByHourSection"/> to an <see cref="OrderReportBob"/>.</summary>
public static class SalesByHourSectionBobExtensions
{
    /// <summary>
    /// Includes sales by store-local hour of placement across business hours, read with
    /// <see cref="SalesByHourSection.ReportKey"/>.
    /// </summary>
    public static OrderReportBob WithSalesByHour(this OrderReportBob bob) => bob.Add(new SalesByHourSection());
}
