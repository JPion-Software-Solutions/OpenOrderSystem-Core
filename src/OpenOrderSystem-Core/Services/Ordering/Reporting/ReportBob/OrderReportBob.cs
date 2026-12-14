using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// Says what an order report should contain: the period it covers and the sections to work out. Pass it to
/// <see cref="IOrderReportingService.GetOrderReportAsync"/>.
/// </summary>
/// <remarks>
/// <para>
/// Only the sections asked for are worked out, and only the data they need is loaded. Sections are added with
/// the extension methods that sit next to each one, such as <c>WithSales()</c> or <c>WithProducts(top: 5)</c>,
/// so a new section needs no change here.
/// </para>
/// <para>
/// Adding a section whose key is already present replaces it. A section added explicitly also takes the place
/// of the default one from <see cref="WithAllSections"/>, so
/// <c>WithAllSections().WithProducts(top: 5)</c> gives every section with the product list cut to five.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var report = await reporting.GetOrderReportAsync(
///     new OrderReportBob(ReportPeriod.Day(today))
///         .WithStatusCounts()
///         .WithSales());
///
/// var sales = report.Get(SalesSection.ReportKey);
/// </code>
/// </example>
public sealed class OrderReportBob
{
    private readonly List<IOrderReportSection> _sections = [];

    /// <summary>Starts a report with no sections.</summary>
    /// <param name="period">The business days to cover.</param>
    /// <exception cref="ArgumentNullException"><paramref name="period"/> is <see langword="null"/>.</exception>
    public OrderReportBob(ReportPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        Period = period;
    }

    /// <summary>The business days to cover.</summary>
    public ReportPeriod Period { get; }

    /// <summary>
    /// Whether every registered section is included, besides those added explicitly. Set by
    /// <see cref="WithAllSections"/>.
    /// </summary>
    public bool IncludesAllSections { get; private set; }

    /// <summary>The sections added explicitly, in the order they were added, one per key.</summary>
    public IReadOnlyList<IOrderReportSection> Sections => _sections;

    /// <summary>
    /// Adds a section, replacing any already added with the same key. Section extension methods call this; call
    /// it directly only for a section without one.
    /// </summary>
    /// <param name="section">The section to add.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="section"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The section's key is null, empty or whitespace.</exception>
    public OrderReportBob Add(IOrderReportSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        if (string.IsNullOrWhiteSpace(section.Key))
            throw new ArgumentException($"{section.GetType().Name} has a null, empty or whitespace key.", nameof(section));

        var index = _sections.FindIndex(s => string.Equals(s.Key, section.Key, StringComparison.Ordinal));
        if (index >= 0) _sections[index] = section;
        else _sections.Add(section);

        return this;
    }

    /// <summary>
    /// Includes every section in the <see cref="IOrderReportSectionCatalog"/>, with its defaults, except where a
    /// section with the same key is added explicitly.
    /// </summary>
    /// <remarks>
    /// The sections are found by the reporting service when the report is built, not here, so the order of this
    /// call and the explicit ones does not matter.
    /// </remarks>
    /// <returns>This builder.</returns>
    public OrderReportBob WithAllSections()
    {
        IncludesAllSections = true;
        return this;
    }
}
