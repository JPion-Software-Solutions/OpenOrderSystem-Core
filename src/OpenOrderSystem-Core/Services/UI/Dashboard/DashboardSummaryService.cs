// OpenOrderSystem.Core/Services/UI/Dashboard/DashboardSummaryService.cs

using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Queries;
using OpenOrderSystem.Core.Services.Ordering.Queries.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Interfaces;
using OpenOrderSystem.Core.Services.UI.Dashboard.Interfaces;

namespace OpenOrderSystem.Core.Services.UI.Dashboard;

/// <inheritdoc cref="IDashboardSummaryService"/>
/// <remarks>
/// Each call builds three reports (today, the day before and the same day last week) and reads the queue and the
/// main stage boards. The page polls it about once a minute.
/// </remarks>
public sealed class DashboardSummaryService(
    IOrderQueryService orders,
    IOrderReportingService reporting,
    ITimekeepingService timekeeping,
    ITimeNormalizationService time,
    IConfigurationStore config) : IDashboardSummaryService
{
    /// <summary>How many queued orders the summary lists.</summary>
    public const int QueuePreviewSize = 5;

    /// <summary>How many best sellers the summary lists.</summary>
    public const int TopProductCount = 5;

    private static readonly TimeSpan ONE_HOUR = TimeSpan.FromHours(1);
    private static readonly TimeSpan FULL_DAY = TimeSpan.FromDays(1);

    /// <inheritdoc/>
    public async Task<DashboardSummary> GetSummaryAsync(bool includeBusiness)
    {
        var today = await reporting.GetCurrentBusinessDayAsync();
        var now = await time.GetLocalTime();
        var endOfDay = await config.GetConfigurationAsync(OrderingConfigKeys.EndOfDay, OrderingConfigKeys.DefaultEndOfDay);

        var todayBob = new OrderReportBob(ReportPeriod.Day(today)).WithStatusCounts().WithSalesByHour();
        if (includeBusiness)
        {
            todayBob.WithSales().WithProducts(TopProductCount).WithSalesByOrigin()
                .WithCanceled().WithWaste().WithComp();
        }

        var todayReport = await reporting.GetOrderReportAsync(todayBob);
        var yesterdayHours = await GetHoursAsync(today.AddDays(-1));
        var lastWeekHours = await GetHoursAsync(today.AddDays(-7));
        var todayHours = todayReport.Get(SalesByHourSection.ReportKey).Hours;

        // Every hour open on any of the three days, in business-day order (see SalesByHourSection).
        var hours = todayHours.Concat(yesterdayHours).Concat(lastWeekHours)
            .Select(h => h.Hour).Distinct()
            .OrderBy(h => Position(h, endOfDay))
            .ToList();
        var todayByHour = todayHours.ToDictionary(h => h.Hour, h => h.Figures);
        var yesterdayByHour = yesterdayHours.ToDictionary(h => h.Hour, h => h.Figures);
        var lastWeekByHour = lastWeekHours.ToDictionary(h => h.Hour, h => h.Figures);

        // Up to now: every hour that starts no later in the business day than the current one.
        var nowPosition = Position(now.Hour, endOfDay);
        bool UpToNow(int hour) => Position(hour, endOfDay) <= nowPosition;

        SalesFigures? Lookup(Dictionary<int, SalesFigures> byHour, int hour) => byHour.GetValueOrDefault(hour);
        int OrdersIn(Dictionary<int, SalesFigures> byHour, IEnumerable<int> which) =>
            which.Sum(h => Lookup(byHour, h)?.Orders ?? 0);

        var pace = new DashboardPace(
            hours.Select(h => new DashboardPaceHour(
                h,
                Lookup(todayByHour, h)?.Orders ?? 0,
                Lookup(yesterdayByHour, h)?.Orders ?? 0,
                Lookup(lastWeekByHour, h)?.Orders ?? 0)).ToList(),
            hours.Contains(now.Hour) ? now.Hour : null,
            OrdersIn(todayByHour, hours),
            new DashboardPaceTotals(OrdersIn(yesterdayByHour, hours.Where(UpToNow)), OrdersIn(yesterdayByHour, hours)),
            new DashboardPaceTotals(OrdersIn(lastWeekByHour, hours.Where(UpToNow)), OrdersIn(lastWeekByHour, hours)));

        DashboardBusiness? business = null;
        if (includeBusiness)
        {
            var lastWeekSales = await GetSalesAsync(today.AddDays(-7));
            var lastWeekByNow = hours.Where(UpToNow).Select(h => Lookup(lastWeekByHour, h)).OfType<SalesFigures>().ToList();

            business = new DashboardBusiness(
                todayReport.Get(SalesSection.ReportKey),
                new DashboardSalesTotal(lastWeekByNow.Sum(f => f.Orders), lastWeekByNow.Sum(f => f.Subtotal)),
                lastWeekSales,
                hours.Select(h => new DashboardSalesHour(
                    h,
                    Lookup(todayByHour, h)?.Subtotal ?? 0,
                    Lookup(lastWeekByHour, h)?.Subtotal ?? 0)).ToList(),
                todayReport.Get(ProductsSection.ReportKey),
                todayReport.Get(SalesByOriginSection.ReportKey),
                todayReport.Get(CanceledSection.ReportKey),
                todayReport.Get(WasteSection.ReportKey),
                todayReport.Get(CompSection.ReportKey));
        }

        var channels = await timekeeping.GetChannelStatusesAsync();
        var queue = await orders.GetQueueAsync();

        return new DashboardSummary(
            DateTimeOffset.UtcNow,
            today,
            await time.GetLocalTimezoneId(),
            channels.Select(c => new DashboardChannelStatus(c.Channel, c.Opens, c.Closes, c.IsAcceptingOrders)).ToList(),
            todayReport.Get(StatusSection.ReportKey),
            await GetStageLoadAsync(today),
            new DashboardQueue(
                queue.Count,
                queue.Take(QueuePreviewSize).Select(o => new DashboardQueuedOrder(
                    o.OrderNumber,
                    o.CustomerShortName,
                    o.Queue!.ScheduledFor,
                    o.ItemCount,
                    o.Queue.EntryStageName,
                    o.OrderOrigin)).ToList()),
            pace,
            business);
    }

    /// <summary>A past day's sales by hour, or none when the day is before the store's first business day.</summary>
    private async Task<IReadOnlyList<HourlySales>> GetHoursAsync(DateOnly day)
    {
        try
        {
            var report = await reporting.GetOrderReportAsync(new OrderReportBob(ReportPeriod.Day(day)).WithSalesByHour());
            return report.Get(SalesByHourSection.ReportKey).Hours;
        }
        catch (ArgumentOutOfRangeException)
        {
            return [];
        }
    }

    /// <summary>A past day's sales, or zeros when the day is before the store's first business day.</summary>
    private async Task<SalesFigures> GetSalesAsync(DateOnly day)
    {
        try
        {
            var report = await reporting.GetOrderReportAsync(new OrderReportBob(ReportPeriod.Day(day)).WithSales());
            return report.Get(SalesSection.ReportKey);
        }
        catch (ArgumentOutOfRangeException)
        {
            return new SalesFigures(0, 0, 0, 0);
        }
    }

    /// <summary>
    /// Each main chain's stages with their order counts: every order in progress, plus those completed today.
    /// </summary>
    private async Task<IReadOnlyList<DashboardStageChain>> GetStageLoadAsync(DateOnly today)
    {
        var filter = new OrderStageFilter { BusinessDay = today, BusinessDayLimitsCompletedOnly = true };
        var result = new List<DashboardStageChain>();

        foreach (var chain in (await orders.GetStageChainsAsync()).Where(c => !c.IsShadow))
        {
            if (await orders.GetStageBoardAsync(chain.HeaderId, filter) is not { } board)
                continue;

            result.Add(new DashboardStageChain(
                board.Name,
                board.Stages.Select(s => new DashboardStageLoad(
                    s.Name, s.Orders.Count, s.Flags.HasFlag(OrderStageFlags.IsTerminal))).ToList()));
        }

        return result;
    }

    /// <summary>
    /// Where a clock hour falls in the business day, for ordering, measured from the hour's last moment so the hour
    /// holding end of day comes first. The same measure as <see cref="SalesByHourSection"/>.
    /// </summary>
    private static long Position(int hour, TimeOnly endOfDay)
    {
        var ticks = ((hour + 1) * ONE_HOUR - endOfDay.ToTimeSpan()).Ticks - 1;
        return (ticks % FULL_DAY.Ticks + FULL_DAY.Ticks) % FULL_DAY.Ticks;
    }
}
