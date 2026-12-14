using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// Canceled or abandoned orders, with the value they would have had.
/// </summary>
[ReportSection(KeyName)]
public sealed class CanceledSection : OrderReportSection<SalesFigures>
{
    /// <summary>The section's key.</summary>
    public const string KeyName = "canceled";

    /// <summary>The key to read the section from a report with.</summary>
    public static readonly ReportKey<SalesFigures> ReportKey = new(KeyName);

    /// <summary>Creates the section.</summary>
    public CanceledSection() : base(ReportKey) { }

    /// <inheritdoc/>
    public override OrderReportNeeds Needs => OrderReportNeeds.LineItems;

    /// <inheritdoc/>
    public override SalesFigures Build(OrderReportContext context) => context.Figures(context.Canceled);
}

/// <summary>Adds <see cref="CanceledSection"/> to an <see cref="OrderReportBob"/>.</summary>
public static class CanceledSectionBobExtensions
{
    /// <summary>Includes the count and value of canceled or abandoned orders, read with <see cref="CanceledSection.ReportKey"/>.</summary>
    public static OrderReportBob WithCanceled(this OrderReportBob bob) => bob.Add(new CanceledSection());
}
