using System.Diagnostics.CodeAnalysis;
using OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;

/// <summary>
/// An order report: the sections asked for in its <see cref="OrderReportBob"/>, keyed by section.
/// </summary>
/// <remarks>
/// <para>
/// Read a section with its typed key, such as <c>report.Get(SalesSection.ReportKey)</c>. Only the sections that
/// were asked for are present; use <see cref="TryGet{T}"/> when a report may not have one.
/// </para>
/// <para>
/// To report something new, write a new <see cref="IOrderReportSection"/> in <c>Reporting/ReportBob</c>, with its
/// <see cref="OrderReportBob"/> extension method. Nothing here changes.
/// </para>
/// </remarks>
public sealed class OrderReport
{
    /// <summary>Creates a report.</summary>
    /// <param name="period">The business days covered.</param>
    /// <param name="generatedAt">When the report was built.</param>
    /// <param name="data">Each section's data, keyed by <see cref="IOrderReportSection.Key"/>. Copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="period"/> or <paramref name="data"/> is <see langword="null"/>.</exception>
    public OrderReport(ReportPeriod period, DateTimeOffset generatedAt, IReadOnlyDictionary<string, object> data)
    {
        ArgumentNullException.ThrowIfNull(period);
        ArgumentNullException.ThrowIfNull(data);
        Period = period;
        GeneratedAt = generatedAt;
        Data = new Dictionary<string, object>(data, StringComparer.Ordinal).AsReadOnly();
    }

    /// <summary>The business days covered.</summary>
    public ReportPeriod Period { get; }

    /// <summary>When the report was built. Orders still in progress can change afterwards.</summary>
    public DateTimeOffset GeneratedAt { get; }

    /// <summary>
    /// Each section's data, keyed by <see cref="IOrderReportSection.Key"/>. Prefer <see cref="Get{T}"/>, which
    /// types it; this is for code that handles sections generically, such as a serializer.
    /// </summary>
    public IReadOnlyDictionary<string, object> Data { get; }

    /// <summary>Whether the report has the section.</summary>
    /// <param name="key">The section's key, such as <see cref="SalesSection.KeyName"/>.</param>
    public bool Contains(string key) => Data.ContainsKey(key);

    /// <summary>
    /// A section's data.
    /// </summary>
    /// <typeparam name="T">The data the section produces.</typeparam>
    /// <param name="key">The section's key, such as <see cref="SalesSection.ReportKey"/>.</param>
    /// <returns>The section's data.</returns>
    /// <exception cref="KeyNotFoundException">The section was not asked for.</exception>
    /// <exception cref="InvalidCastException">The section's data is not a <typeparamref name="T"/>.</exception>
    public T Get<T>(ReportKey<T> key) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!Data.TryGetValue(key.Name, out var value))
            throw new KeyNotFoundException($"The report has no \"{key.Name}\" section. Add it to the {nameof(OrderReportBob)} the report was built from.");

        return value is T typed
            ? typed
            : throw new InvalidCastException($"The report's \"{key.Name}\" section is a {value.GetType().Name}, not a {typeof(T).Name}.");
    }

    /// <summary>
    /// A section's data, if the report has it.
    /// </summary>
    /// <typeparam name="T">The data the section produces.</typeparam>
    /// <param name="key">The section's key, such as <see cref="SalesSection.ReportKey"/>.</param>
    /// <param name="value">The section's data, when present.</param>
    /// <returns><see langword="true"/> if the report has the section and its data is a <typeparamref name="T"/>.</returns>
    public bool TryGet<T>(ReportKey<T> key, [MaybeNullWhen(false)] out T value) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Data.TryGetValue(key.Name, out var found) && found is T typed)
        {
            value = typed;
            return true;
        }

        value = default;
        return false;
    }
}

/// <summary>
/// The business days a report covers, inclusive. A single day has <see cref="FirstDay"/> equal to
/// <see cref="LastDay"/>.
/// </summary>
/// <remarks>
/// An order belongs to the business day encoded in its order number, the day it was placed.
/// </remarks>
public sealed record ReportPeriod(DateOnly FirstDay, DateOnly LastDay)
{
    /// <summary>A period of one business day.</summary>
    /// <param name="day">The business day.</param>
    public static ReportPeriod Day(DateOnly day) => new(day, day);

    /// <summary>A period of seven business days.</summary>
    /// <param name="starting">The first business day. The last is six days after it.</param>
    public static ReportPeriod Week(DateOnly starting) => new(starting, starting.AddDays(6));

    /// <summary>A period from one business day to another, both included.</summary>
    /// <param name="startDate">The first business day.</param>
    /// <param name="endDate">The last business day. Not checked here; the reporting service rejects one before <paramref name="startDate"/>.</param>
    public static ReportPeriod Create(DateOnly startDate, DateOnly endDate) => new(startDate, endDate);
}

/// <summary>
/// How many orders are in each status. Every order is in exactly one, so the four add up to <see cref="Placed"/>.
/// </summary>
/// <param name="Placed">Every order placed in the period.</param>
/// <param name="Queued">Waiting in the queue to be promoted into a stage.</param>
/// <param name="InProgress">In a stage, not yet complete.</param>
/// <param name="Fulfilled">Complete: reached a terminal stage.</param>
/// <param name="Canceled">
/// Canceled or abandoned: flagged <c>IsCanceled</c>, or neither queued nor in any stage. Every order is placed
/// into the queue, so one that is in neither has been taken out of the flow.
/// </param>
public sealed record OrderStatusCounts(int Placed, int Queued, int InProgress, int Fulfilled, int Canceled);

/// <summary>
/// The count and value of a set of orders.
/// </summary>
/// <param name="Orders">How many orders.</param>
/// <param name="Items">How many items: the sum of every line's quantity.</param>
/// <param name="Subtotal">The sum of their subtotals.</param>
/// <param name="AverageOrder">The mean subtotal, or zero when there are no orders.</param>
public sealed record SalesFigures(int Orders, int Items, decimal Subtotal, decimal AverageOrder);

/// <summary>Sales from one order origin.</summary>
public sealed record OriginSales(string Origin, SalesFigures Figures);

/// <summary>Sales placed in one store-local hour (0–23) of the period.</summary>
public sealed record HourlySales(int Hour, SalesFigures Figures);

/// <summary>
/// Sales by the store-local hour they were placed in, across the site's business hours.
/// </summary>
/// <param name="Hours">
/// Every hour the site schedule has open on any day of the period, in business-day order: from the earliest
/// opening, with hours after midnight last. Hours with no sales are included, with zero figures. Only orders
/// placed within business hours are counted here.
/// </param>
/// <param name="OutOfHours">
/// The orders placed outside business hours, or <see langword="null"/> when there are none. A production site
/// shouldn't have any; they come from a channel open longer than the site, or from hours changed after the fact.
/// </param>
public sealed record SalesByHour(IReadOnlyList<HourlySales> Hours, SalesFigures? OutOfHours);

/// <summary>
/// Sales of one product.
/// </summary>
/// <param name="ProductId">The product, or <see langword="null"/> for lines whose product has been deleted, grouped by name.</param>
/// <param name="ProductName">The name on the most recent order line.</param>
/// <param name="Quantity">Items sold.</param>
/// <param name="Revenue">The sum of its line totals.</param>
/// <param name="Orders">How many orders included it.</param>
public sealed record ProductSales(Guid? ProductId, string ProductName, int Quantity, decimal Revenue, int Orders);
