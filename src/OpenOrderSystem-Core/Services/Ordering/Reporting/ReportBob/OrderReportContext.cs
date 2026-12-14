using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Ordering.OrderNumbers;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// What a report section builds from: the period's orders, loaded once and shared by every section in the
/// report, with the classifications and sums sections have in common.
/// </summary>
/// <remarks>
/// <para>
/// Every order placed in the period has exactly one status. Canceled orders are flagged <c>IsCanceled</c>, or are
/// neither queued nor in a stage: every order is placed into the queue, so one in neither has been taken out of the
/// flow. <see cref="Live"/> is the rest, and <see cref="Sales"/> is the live orders not flagged waste or comp.
/// </para>
/// <para>
/// Line items and the local time zone are only loaded when a section in the report asks for them through
/// <see cref="IOrderReportSection.Needs"/>. Reading them otherwise throws <see cref="InvalidOperationException"/>.
/// Money is the sum of line totals, options included, before order-level adjustments such as promotions.
/// </para>
/// </remarks>
public sealed class OrderReportContext
{
    private const OrderHeaderFlags NOT_SALES = OrderHeaderFlags.IsWaste | OrderHeaderFlags.IsComp;

    private readonly IReadOnlySet<Guid> _queued;
    private readonly TimeZoneInfo? _timeZone;
    private readonly Schedule? _siteSchedule;
    private readonly TimeOnly _endOfDay;
    private IReadOnlyList<OrderHeader>? _canceled;
    private IReadOnlyList<OrderHeader>? _live;
    private IReadOnlyList<OrderHeader>? _sales;

    /// <summary>Creates the context for one report.</summary>
    /// <param name="period">The business days covered.</param>
    /// <param name="numbering">How the site's order numbers encode business days.</param>
    /// <param name="orders">Every order placed in the period, with line items when <paramref name="loaded"/> includes them.</param>
    /// <param name="queued">The ids of the period's orders that are in the queue.</param>
    /// <param name="loaded">What was loaded beyond headers and queue state.</param>
    /// <param name="timeZone">The store's local time zone, when <paramref name="loaded"/> includes it.</param>
    /// <param name="siteSchedule">The site schedule, when <paramref name="loaded"/> includes <see cref="OrderReportNeeds.Schedule"/> and one exists.</param>
    /// <param name="endOfDay">The end of day, when <paramref name="loaded"/> includes <see cref="OrderReportNeeds.Schedule"/>.</param>
    internal OrderReportContext(
        ReportPeriod period,
        OrderNumbering numbering,
        IReadOnlyList<OrderHeader> orders,
        IReadOnlySet<Guid> queued,
        OrderReportNeeds loaded,
        TimeZoneInfo? timeZone,
        Schedule? siteSchedule = null,
        TimeOnly endOfDay = default)
    {
        Period = period;
        Numbering = numbering;
        Orders = orders;
        _queued = queued;
        Loaded = loaded;
        _timeZone = timeZone;
        _siteSchedule = siteSchedule;
        _endOfDay = endOfDay;
    }

    /// <summary>The business days covered.</summary>
    public ReportPeriod Period { get; }

    /// <summary>How the site's order numbers encode business days. Always loaded.</summary>
    public OrderNumbering Numbering { get; }

    /// <summary>The business day an order belongs to: the one in its order number.</summary>
    public DateOnly BusinessDayOf(OrderHeader order) => Numbering.BusinessDayOf(order.OrderNumber);

    /// <summary>What was loaded beyond order headers and queue state.</summary>
    public OrderReportNeeds Loaded { get; }

    /// <summary>Every order placed in the period, in no particular order.</summary>
    public IReadOnlyList<OrderHeader> Orders { get; }

    /// <summary>The canceled or abandoned orders.</summary>
    public IReadOnlyList<OrderHeader> Canceled => _canceled ??= Orders.Where(IsCanceled).ToList();

    /// <summary>The orders that are not canceled: queued, in progress or fulfilled.</summary>
    public IReadOnlyList<OrderHeader> Live => _live ??= Orders.Where(o => !IsCanceled(o)).ToList();

    /// <summary>The live orders not flagged waste or comp.</summary>
    public IReadOnlyList<OrderHeader> Sales => _sales ??= Live.Where(o => (o.Flags & NOT_SALES) == 0).ToList();

    /// <summary>
    /// The store's local time zone.
    /// </summary>
    /// <exception cref="InvalidOperationException">No section in the report asked for <see cref="OrderReportNeeds.LocalTimeZone"/>.</exception>
    public TimeZoneInfo LocalTimeZone =>
        _timeZone ?? throw NotLoaded(OrderReportNeeds.LocalTimeZone);

    /// <summary>
    /// The site schedule, the one with no channels, which gives the business hours. Reports always use it, whatever
    /// channel an order came from.
    /// </summary>
    /// <returns>The schedule, or <see langword="null"/> when there isn't one, which means closed every day.</returns>
    /// <exception cref="InvalidOperationException">No section in the report asked for <see cref="OrderReportNeeds.Schedule"/>.</exception>
    public Schedule? SiteSchedule =>
        Loaded.HasFlag(OrderReportNeeds.Schedule) ? _siteSchedule : throw NotLoaded(OrderReportNeeds.Schedule);

    /// <summary>The local time the business day rolls over.</summary>
    /// <exception cref="InvalidOperationException">No section in the report asked for <see cref="OrderReportNeeds.Schedule"/>.</exception>
    public TimeOnly EndOfDay =>
        Loaded.HasFlag(OrderReportNeeds.Schedule) ? _endOfDay : throw NotLoaded(OrderReportNeeds.Schedule);

    /// <summary>Whether the order is waiting in the queue.</summary>
    public bool IsQueued(OrderHeader order) => _queued.Contains(order.Id);

    /// <summary>Whether the order is canceled: flagged <c>IsCanceled</c>, or neither queued nor in a stage.</summary>
    public bool IsCanceled(OrderHeader order) =>
        order.Flags.HasFlag(OrderHeaderFlags.IsCanceled) || (order.CurrentStageId is null && !IsQueued(order));

    /// <summary>
    /// The order's line items.
    /// </summary>
    /// <exception cref="InvalidOperationException">No section in the report asked for <see cref="OrderReportNeeds.LineItems"/>.</exception>
    public IReadOnlyList<OrderLine> LinesOf(OrderHeader order) =>
        Loaded.HasFlag(OrderReportNeeds.LineItems) ? order.LineItems : throw NotLoaded(OrderReportNeeds.LineItems);

    /// <summary>
    /// The order's subtotal: the sum of its line totals.
    /// </summary>
    /// <exception cref="InvalidOperationException">No section in the report asked for <see cref="OrderReportNeeds.LineItems"/>.</exception>
    public decimal Subtotal(OrderHeader order) => LinesOf(order).Sum(l => l.UnitPrice * l.Quantity);

    /// <summary>
    /// The count and value of a set of orders.
    /// </summary>
    /// <param name="orders">The orders, usually one of <see cref="Sales"/>, <see cref="Live"/> or <see cref="Canceled"/>, or a group of one.</param>
    /// <returns>The figures. No orders gives all zeros.</returns>
    /// <exception cref="InvalidOperationException">No section in the report asked for <see cref="OrderReportNeeds.LineItems"/>.</exception>
    public SalesFigures Figures(IEnumerable<OrderHeader> orders)
    {
        var list = orders as IReadOnlyCollection<OrderHeader> ?? orders.ToList();
        var subtotal = list.Sum(Subtotal);
        return new SalesFigures(
            list.Count,
            list.Sum(o => LinesOf(o).Sum(l => l.Quantity)),
            subtotal,
            list.Count == 0 ? 0m : Math.Round(subtotal / list.Count, 2, MidpointRounding.AwayFromZero));
    }

    private static InvalidOperationException NotLoaded(OrderReportNeeds need) =>
        new($"{need} was not loaded for this report. A section that reads it must include {nameof(OrderReportNeeds)}.{need} in its {nameof(IOrderReportSection.Needs)}.");
}
