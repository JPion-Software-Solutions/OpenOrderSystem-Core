using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// How many of the period's orders are in each status. Needs no line items, so it is the cheapest section.
/// </summary>
[ReportSection(KeyName)]
public sealed class StatusSection : OrderReportSection<OrderStatusCounts>
{
    /// <summary>The section's key.</summary>
    public const string KeyName = "status";

    /// <summary>The key to read the section from a report with.</summary>
    public static readonly ReportKey<OrderStatusCounts> ReportKey = new(KeyName);

    /// <summary>Creates the section.</summary>
    public StatusSection() : base(ReportKey) { }

    /// <inheritdoc/>
    public override OrderReportNeeds Needs => OrderReportNeeds.None;

    /// <inheritdoc/>
    public override OrderStatusCounts Build(OrderReportContext context)
    {
        var live = context.Live;
        return new OrderStatusCounts(
            Placed: context.Orders.Count,
            Queued: live.Count(context.IsQueued),
            InProgress: live.Count(o => !context.IsQueued(o) && !o.Flags.HasFlag(OrderHeaderFlags.IsFulfilled)),
            Fulfilled: live.Count(o => !context.IsQueued(o) && o.Flags.HasFlag(OrderHeaderFlags.IsFulfilled)),
            Canceled: context.Canceled.Count);
    }
}

/// <summary>Adds <see cref="StatusSection"/> to an <see cref="OrderReportBob"/>.</summary>
public static class StatusSectionBobExtensions
{
    /// <summary>Includes how many orders are in each status, read with <see cref="StatusSection.ReportKey"/>.</summary>
    public static OrderReportBob WithStatusCounts(this OrderReportBob bob) => bob.Add(new StatusSection());
}
