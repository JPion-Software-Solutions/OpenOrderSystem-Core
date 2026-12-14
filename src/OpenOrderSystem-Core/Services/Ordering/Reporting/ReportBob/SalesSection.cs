using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// Count and value of the sales: live orders not flagged waste or comp.
/// </summary>
[ReportSection(KeyName)]
public sealed class SalesSection : OrderReportSection<SalesFigures>
{
    /// <summary>The section's key.</summary>
    public const string KeyName = "sales";

    /// <summary>The key to read the section from a report with.</summary>
    public static readonly ReportKey<SalesFigures> ReportKey = new(KeyName);

    /// <summary>Creates the section.</summary>
    public SalesSection() : base(ReportKey) { }

    /// <inheritdoc/>
    public override OrderReportNeeds Needs => OrderReportNeeds.LineItems;

    /// <inheritdoc/>
    public override SalesFigures Build(OrderReportContext context) => context.Figures(context.Sales);
}

/// <summary>Adds <see cref="SalesSection"/> to an <see cref="OrderReportBob"/>.</summary>
public static class SalesSectionBobExtensions
{
    /// <summary>Includes the count and value of the sales, read with <see cref="SalesSection.ReportKey"/>.</summary>
    public static OrderReportBob WithSales(this OrderReportBob bob) => bob.Add(new SalesSection());
}
