using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

/// <summary>
/// Scoped, read-only service that aggregates orders into reports. Looking up and laying out individual orders
/// belongs to <see cref="Queries.Interfaces.IOrderQueryService"/>.
/// </summary>
/// <remarks>
/// It only gathers figures. Formatting, sending and scheduling reports are up to its callers, such as the
/// ordering report job.
/// </remarks>
public interface IOrderReportingService
{
    /// <summary>The store's current business day, for building a <see cref="ReportPeriod"/>.</summary>
    Task<DateOnly> GetCurrentBusinessDayAsync();

    /// <summary>
    /// Builds a report of the orders placed in a period, with only the sections <paramref name="bob"/> asks for.
    /// </summary>
    /// <remarks>
    /// The period's orders are loaded once, with only the data the requested sections need, and every section is
    /// worked out from them. A builder with no sections gives a report with no data, without reading the database.
    /// </remarks>
    /// <param name="bob">The period and the sections to include.</param>
    /// <returns>The report. A period with no orders gives sections of zeros and empty lists.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bob"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><see cref="ReportPeriod.LastDay"/> is before <see cref="ReportPeriod.FirstDay"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A day is outside the order number range: before business day zero, or too far after it. Only checked when the
    /// report has sections.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A section read data it did not declare in <see cref="IOrderReportSection.Needs"/>, or returned
    /// <see langword="null"/>.
    /// </exception>
    Task<OrderReport> GetOrderReportAsync(OrderReportBob bob);
}
