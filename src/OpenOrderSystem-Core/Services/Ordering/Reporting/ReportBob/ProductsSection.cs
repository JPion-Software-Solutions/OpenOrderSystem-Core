using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// The products sold, most items sold first, then most revenue, then by name.
/// </summary>
/// <remarks>
/// Lines are grouped by product. Lines whose product has been deleted are grouped by name, ignoring case, and
/// carry the name from the most recent order line.
/// </remarks>
[ReportSection(KeyName)]
public sealed class ProductsSection : OrderReportSection<IReadOnlyList<ProductSales>>
{
    /// <summary>The section's key.</summary>
    public const string KeyName = "products";

    /// <summary>The key to read the section from a report with.</summary>
    public static readonly ReportKey<IReadOnlyList<ProductSales>> ReportKey = new(KeyName);

    /// <summary>Creates the section with every product sold. This is what <see cref="OrderReportBob.WithAllSections"/> uses.</summary>
    public ProductsSection() : this(null) { }

    /// <summary>Creates the section, optionally keeping only the best sellers.</summary>
    /// <param name="top">How many products to keep, or <see langword="null"/> for all of them.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="top"/> is less than 1.</exception>
    public ProductsSection(int? top) : base(ReportKey)
    {
        if (top is < 1) throw new ArgumentOutOfRangeException(nameof(top), top, "Keep at least one product, or pass null for all.");
        Top = top;
    }

    /// <summary>How many products are kept, or <see langword="null"/> for all of them.</summary>
    public int? Top { get; }

    /// <inheritdoc/>
    public override OrderReportNeeds Needs => OrderReportNeeds.LineItems;

    /// <inheritdoc/>
    public override IReadOnlyList<ProductSales> Build(OrderReportContext context)
    {
        var products = context.Sales
            .SelectMany(o => context.LinesOf(o).Select(l => (Order: o, Line: l)))
            .GroupBy(x => x.Line.ProductId is { } id ? id.ToString() : "name:" + x.Line.ProductName.ToUpperInvariant())
            .Select(g =>
            {
                var latest = g.MaxBy(x => x.Order.OrderDate).Line;
                return new ProductSales(
                    latest.ProductId,
                    latest.ProductName,
                    g.Sum(x => x.Line.Quantity),
                    g.Sum(x => x.Line.UnitPrice * x.Line.Quantity),
                    g.Select(x => x.Order.Id).Distinct().Count());
            })
            .OrderByDescending(p => p.Quantity).ThenByDescending(p => p.Revenue).ThenBy(p => p.ProductName, StringComparer.OrdinalIgnoreCase);

        return (Top is { } top ? products.Take(top) : products).ToList();
    }
}

/// <summary>Adds <see cref="ProductsSection"/> to an <see cref="OrderReportBob"/>.</summary>
public static class ProductsSectionBobExtensions
{
    /// <summary>Includes the products sold, read with <see cref="ProductsSection.ReportKey"/>.</summary>
    /// <param name="bob">The report builder.</param>
    /// <param name="top">How many best sellers to keep, or <see langword="null"/> for every product sold.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="top"/> is less than 1.</exception>
    public static OrderReportBob WithProducts(this OrderReportBob bob, int? top = null) => bob.Add(new ProductsSection(top));
}
