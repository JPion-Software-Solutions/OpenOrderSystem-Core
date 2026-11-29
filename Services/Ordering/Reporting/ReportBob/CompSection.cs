using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

/// <summary>
/// Orders flagged as comp: given away. Not part of the sales.
/// </summary>
[ReportSection(KeyName)]
public sealed class CompSection : OrderReportSection<SalesFigures>
{
    /// <summary>The section's key.</summary>
    public const string KeyName = "comp";

    /// <summary>The key to read the section from a report with.</summary>
    public static readonly ReportKey<SalesFigures> ReportKey = new(KeyName);

    /// <summary>Creates the section.</summary>
    public CompSection() : base(ReportKey) { }

    /// <inheritdoc/>
    public override OrderReportNeeds Needs => OrderReportNeeds.LineItems;

    /// <inheritdoc/>
    public override SalesFigures Build(OrderReportContext context) => context.Figures(context.Live.Where(o => o.Flags.HasFlag(OrderHeaderFlags.IsComp)));
}

/// <summary>Adds <see cref="CompSection"/> to an <see cref="OrderReportBob"/>.</summary>
public static class CompSectionBobExtensions
{
    /// <summary>Includes the count and value of orders flagged as comp, read with <see cref="CompSection.ReportKey"/>.</summary>
    public static OrderReportBob WithComp(this OrderReportBob bob) => bob.Add(new CompSection());
}
