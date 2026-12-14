using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// Sales by order origin, largest subtotal first. Origins are grouped ignoring case.
/// </summary>
[ReportSection(KeyName)]
public sealed class SalesByOriginSection : OrderReportSection<IReadOnlyList<OriginSales>>
{
    /// <summary>The section's key.</summary>
    public const string KeyName = "sales.by-origin";

    /// <summary>The key to read the section from a report with.</summary>
    public static readonly ReportKey<IReadOnlyList<OriginSales>> ReportKey = new(KeyName);

    /// <summary>Creates the section.</summary>
    public SalesByOriginSection() : base(ReportKey) { }

    /// <inheritdoc/>
    public override OrderReportNeeds Needs => OrderReportNeeds.LineItems;

    /// <inheritdoc/>
    public override IReadOnlyList<OriginSales> Build(OrderReportContext context) =>
        context.Sales
            .GroupBy(o => o.OrderOrigin, StringComparer.OrdinalIgnoreCase)
            .Select(g => new OriginSales(g.Key, context.Figures(g)))
            .OrderByDescending(o => o.Figures.Subtotal).ThenBy(o => o.Origin, StringComparer.OrdinalIgnoreCase)
            .ToList();
}

/// <summary>Adds <see cref="SalesByOriginSection"/> to an <see cref="OrderReportBob"/>.</summary>
public static class SalesByOriginSectionBobExtensions
{
    /// <summary>Includes sales by order origin, read with <see cref="SalesByOriginSection.ReportKey"/>.</summary>
    public static OrderReportBob WithSalesByOrigin(this OrderReportBob bob) => bob.Add(new SalesByOriginSection());
}
