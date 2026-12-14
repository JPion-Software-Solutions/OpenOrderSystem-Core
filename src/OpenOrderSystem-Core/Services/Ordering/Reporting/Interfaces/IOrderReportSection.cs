using OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

/// <summary>
/// One piece of an order report: a named figure or breakdown, worked out from the period's orders.
/// </summary>
/// <remarks>
/// <para>
/// Derive from <see cref="OrderReportSection{T}"/> rather than implementing this directly. Mark the class with
/// <see cref="ReportSectionAttribute"/> and give it an <see cref="OrderReportBob"/> extension method, such as
/// <c>WithSales()</c>, in the same file.
/// </para>
/// <para>
/// Instances are shared: the one in the <see cref="Interfaces.IOrderReportSectionCatalog"/> is used by every
/// report built with <see cref="OrderReportBob.WithAllSections"/>. Keep them immutable, with any options set
/// in the constructor.
/// </para>
/// </remarks>
public interface IOrderReportSection
{
    /// <summary>The key the section's data is stored under in the report. Matches its <see cref="ReportSectionAttribute"/>.</summary>
    string Key { get; }

    /// <summary>The data the section reads beyond order headers and queue state.</summary>
    OrderReportNeeds Needs { get; }

    /// <summary>Works out the section's data.</summary>
    /// <param name="context">The period's orders, loaded with everything every section in the report needs.</param>
    /// <returns>The section's data. Never <see langword="null"/>; an empty period gives zeros or empty lists.</returns>
    object Build(OrderReportContext context);
}

/// <summary>
/// The base for report sections, typing the data a section produces.
/// </summary>
/// <typeparam name="T">The data the section produces, as read back with <see cref="Dto.OrderReport.Get{T}"/>.</typeparam>
public abstract class OrderReportSection<T> : IOrderReportSection where T : notnull
{
    /// <summary>Initializes the section with its key.</summary>
    /// <param name="key">The section's typed key, usually its static <c>ReportKey</c> field.</param>
    protected OrderReportSection(ReportKey<T> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Key = key.Name;
    }

    /// <inheritdoc/>
    public string Key { get; }

    /// <inheritdoc/>
    public abstract OrderReportNeeds Needs { get; }

    /// <inheritdoc cref="IOrderReportSection.Build"/>
    public abstract T Build(OrderReportContext context);

    object IOrderReportSection.Build(OrderReportContext context) => Build(context);
}
