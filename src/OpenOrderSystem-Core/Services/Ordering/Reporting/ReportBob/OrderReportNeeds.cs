namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// The data a report section needs beyond the period's order headers and queue state, which every report
/// loads.
/// </summary>
/// <remarks>
/// The reporting service combines the needs of every section in a report and loads only what they ask for, so a
/// report of status counts alone never loads a line item. A section that reads data it did not ask for gets an
/// <see cref="InvalidOperationException"/> from <see cref="OrderReportContext"/> rather than silently wrong
/// figures.
/// </remarks>
[Flags]
public enum OrderReportNeeds
{
    /// <summary>Order headers and queue state only.</summary>
    None = 0,

    /// <summary>
    /// The orders' line items, for anything that counts items or money. Read them through
    /// <see cref="OrderReportContext.LinesOf"/> or <see cref="OrderReportContext.Figures"/>.
    /// </summary>
    LineItems = 1 << 0,

    /// <summary>The store's local time zone, read through <see cref="OrderReportContext.LocalTimeZone"/>.</summary>
    LocalTimeZone = 1 << 1,

    /// <summary>
    /// The site schedule and the end of day, read through <see cref="OrderReportContext.SiteSchedule"/> and
    /// <see cref="OrderReportContext.EndOfDay"/>.
    /// </summary>
    Schedule = 1 << 2
}
