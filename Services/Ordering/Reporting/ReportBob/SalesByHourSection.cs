using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// Sales by the store-local hour the order was placed, for every hour that had any, earliest first.
/// </summary>
/// <remarks>
/// The hour is that of the placement time, not the pickup time slot. Over several days, the same hour of each day
/// is added together.
/// </remarks>
[ReportSection(KeyName)]
public sealed class SalesByHourSection : OrderReportSection<IReadOnlyList<HourlySales>>
{
    /// <summary>The section's key.</summary>
    public const string KeyName = "sales.by-hour";

    /// <summary>The key to read the section from a report with.</summary>
    public static readonly ReportKey<IReadOnlyList<HourlySales>> ReportKey = new(KeyName);

    /// <summary>Creates the section.</summary>
    public SalesByHourSection() : base(ReportKey) { }

    /// <inheritdoc/>
    public override OrderReportNeeds Needs => OrderReportNeeds.LineItems | OrderReportNeeds.LocalTimeZone;

    /// <inheritdoc/>
    public override IReadOnlyList<HourlySales> Build(OrderReportContext context)
    {
        var timeZone = context.LocalTimeZone;
        return context.Sales
            .GroupBy(o => TimeZoneInfo.ConvertTime(o.OrderDate, timeZone).Hour)
            .Select(g => new HourlySales(g.Key, context.Figures(g)))
            .OrderBy(h => h.Hour)
            .ToList();
    }
}

/// <summary>Adds <see cref="SalesByHourSection"/> to an <see cref="OrderReportBob"/>.</summary>
public static class SalesByHourSectionBobExtensions
{
    /// <summary>Includes sales by store-local hour of placement, read with <see cref="SalesByHourSection.ReportKey"/>.</summary>
    public static OrderReportBob WithSalesByHour(this OrderReportBob bob) => bob.Add(new SalesByHourSection());
}
