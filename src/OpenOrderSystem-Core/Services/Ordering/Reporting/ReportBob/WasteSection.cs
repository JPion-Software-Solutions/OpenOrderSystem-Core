using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// Orders flagged as waste: made, then thrown away. Not part of the sales.
/// </summary>
[ReportSection(KeyName)]
public sealed class WasteSection : OrderReportSection<SalesFigures>
{
    /// <summary>The section's key.</summary>
    public const string KeyName = "waste";

    /// <summary>The key to read the section from a report with.</summary>
    public static readonly ReportKey<SalesFigures> ReportKey = new(KeyName);

    /// <summary>Creates the section.</summary>
    public WasteSection() : base(ReportKey) { }

    /// <inheritdoc/>
    public override OrderReportNeeds Needs => OrderReportNeeds.LineItems;

    /// <inheritdoc/>
    public override SalesFigures Build(OrderReportContext context) => context.Figures(context.Live.Where(o => o.Flags.HasFlag(OrderHeaderFlags.IsWaste)));
}

/// <summary>Adds <see cref="WasteSection"/> to an <see cref="OrderReportBob"/>.</summary>
public static class WasteSectionBobExtensions
{
    /// <summary>Includes the count and value of orders flagged as waste, read with <see cref="WasteSection.ReportKey"/>.</summary>
    public static OrderReportBob WithWaste(this OrderReportBob bob) => bob.Add(new WasteSection());
}
