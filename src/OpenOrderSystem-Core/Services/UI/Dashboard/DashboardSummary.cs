// OpenOrderSystem.Core/Services/UI/Dashboard/DashboardSummary.cs

using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;

namespace OpenOrderSystem.Core.Services.UI.Dashboard;

/// <summary>
/// What the dashboard's main page shows: how the current business day is going. Built by
/// <see cref="Interfaces.IDashboardSummaryService"/> and served by <c>GET /api/v2/dashboard/summary</c>.
/// </summary>
/// <param name="GeneratedAt">When the summary was built.</param>
/// <param name="BusinessDay">The business day it covers.</param>
/// <param name="TimeZone">The store's IANA time zone, to show times in. Hours in <paramref name="Pace"/> are already in it.</param>
/// <param name="Ordering">Whether each channel is taking orders: the site first, then each channel.</param>
/// <param name="Counts">How many of today's orders are in each status.</param>
/// <param name="Stages">Each main stage chain, with how many orders are in each of its stages.</param>
/// <param name="Queue">The orders waiting in the queue.</param>
/// <param name="Pace">Orders per hour today, against the day before and the same day last week.</param>
/// <param name="Business">
/// Sales figures, or <see langword="null"/> when the user can't see business reports.
/// </param>
public sealed record DashboardSummary(
    DateTimeOffset GeneratedAt,
    DateOnly BusinessDay,
    string TimeZone,
    IReadOnlyList<DashboardChannelStatus> Ordering,
    OrderStatusCounts Counts,
    IReadOnlyList<DashboardStageChain> Stages,
    DashboardQueue Queue,
    DashboardPace Pace,
    DashboardBusiness? Business);

/// <summary>Whether one channel is taking orders, with its hours for the business day.</summary>
/// <param name="Channel">The channel, or <see langword="null"/> for the site as a whole.</param>
/// <param name="Opens">When it opens, or <see langword="null"/> when it is closed all day.</param>
/// <param name="Closes">When it closes, or <see langword="null"/> when it is closed all day.</param>
/// <param name="IsAcceptingOrders">Whether it is taking orders right now.</param>
public sealed record DashboardChannelStatus(string? Channel, DateTimeOffset? Opens, DateTimeOffset? Closes, bool IsAcceptingOrders);

/// <summary>One main stage chain and how full its stages are.</summary>
/// <param name="Name">The chain's name.</param>
/// <param name="Stages">Its stages, in chain order.</param>
public sealed record DashboardStageChain(string Name, IReadOnlyList<DashboardStageLoad> Stages);

/// <summary>How many orders are in one stage.</summary>
/// <param name="Name">The stage's name.</param>
/// <param name="Orders">
/// Orders in the stage. A terminal stage counts only orders placed today; the others count every order still
/// in progress.
/// </param>
/// <param name="IsTerminal">Whether this is the chain's last stage, where complete orders end up.</param>
public sealed record DashboardStageLoad(string Name, int Orders, bool IsTerminal);

/// <summary>The queue: how many orders are waiting, and the first few.</summary>
/// <param name="Total">Every queued order.</param>
/// <param name="Next">The soonest few, soonest first.</param>
public sealed record DashboardQueue(int Total, IReadOnlyList<DashboardQueuedOrder> Next);

/// <summary>One queued order.</summary>
/// <param name="OrderNumber">The plain order number.</param>
/// <param name="CustomerShortName">First name and last initial, or <see langword="null"/> with no customer record.</param>
/// <param name="ScheduledFor">The pickup slot it is queued for.</param>
/// <param name="ItemCount">How many items.</param>
/// <param name="EntryStageName">The stage it enters when promoted.</param>
/// <param name="Origin">Where it came from, such as <c>online</c>.</param>
public sealed record DashboardQueuedOrder(
    int OrderNumber,
    string? CustomerShortName,
    DateTimeOffset ScheduledFor,
    int ItemCount,
    string EntryStageName,
    string Origin);

/// <summary>
/// Orders per store-local hour of placement, today against the business day before and the same day last week,
/// so staff can tell how busy the rest of the day is likely to be.
/// </summary>
/// <remarks>
/// Counts are of sales (waste and comp orders are left out) placed within business hours, as the reporting
/// service's <c>sales.by-hour</c> section counts them.
/// </remarks>
/// <param name="Hours">Every hour open on any of the three days, in business-day order.</param>
/// <param name="CurrentHour">The store-local hour now, or <see langword="null"/> when it is outside <paramref name="Hours"/>.</param>
/// <param name="Today">Today's orders so far.</param>
/// <param name="Yesterday">The day before, up to and including this hour, and all day.</param>
/// <param name="LastWeek">The same day last week, up to and including this hour, and all day.</param>
public sealed record DashboardPace(
    IReadOnlyList<DashboardPaceHour> Hours,
    int? CurrentHour,
    int Today,
    DashboardPaceTotals Yesterday,
    DashboardPaceTotals LastWeek);

/// <summary>Orders placed in one hour on each of the three days.</summary>
public sealed record DashboardPaceHour(int Hour, int Today, int Yesterday, int LastWeek);

/// <summary>A comparison day's orders by this time of day, and over the whole day.</summary>
public sealed record DashboardPaceTotals(int ByNow, int AllDay);

/// <summary>Today's sales, for users who can see business reports.</summary>
/// <param name="Today">Today's sales.</param>
/// <param name="LastWeekByNow">Sales on the same day last week, up to and including this hour.</param>
/// <param name="LastWeekAllDay">Sales on the same day last week, all day.</param>
/// <param name="Hours">Sales by store-local hour, today and the same day last week, in the same hours as the pace.</param>
/// <param name="TopProducts">Today's best sellers, most items sold first.</param>
/// <param name="Origins">Today's sales by origin, largest first.</param>
/// <param name="Canceled">Canceled or abandoned orders today.</param>
/// <param name="Waste">Orders flagged waste today.</param>
/// <param name="Comp">Orders flagged comp today.</param>
public sealed record DashboardBusiness(
    SalesFigures Today,
    DashboardSalesTotal LastWeekByNow,
    SalesFigures LastWeekAllDay,
    IReadOnlyList<DashboardSalesHour> Hours,
    IReadOnlyList<ProductSales> TopProducts,
    IReadOnlyList<OriginSales> Origins,
    SalesFigures Canceled,
    SalesFigures Waste,
    SalesFigures Comp);

/// <summary>A count and subtotal of orders.</summary>
public sealed record DashboardSalesTotal(int Orders, decimal Subtotal);

/// <summary>Sales placed in one hour, today and the same day last week.</summary>
public sealed record DashboardSalesHour(int Hour, decimal Today, decimal LastWeek);
