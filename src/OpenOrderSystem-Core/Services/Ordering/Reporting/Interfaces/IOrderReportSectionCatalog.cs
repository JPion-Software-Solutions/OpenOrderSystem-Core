using System.Diagnostics.CodeAnalysis;
using OpenOrderSystem.Core.Services.__BuilderExtensions;
using OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

/// <summary>
/// The registered order report sections, found at startup by
/// <see cref="OrderingBuilderExtensions.AddOosOrderingServices"/>. What
/// <see cref="OrderReportBob.WithAllSections"/> expands to.
/// </summary>
/// <remarks>
/// Each entry is one instance of a class marked with <see cref="ReportSectionAttribute"/>, created with its
/// parameterless constructor, so it carries the section's defaults. The instances are shared across reports.
/// </remarks>
public interface IOrderReportSectionCatalog
{
    /// <summary>Every registered section, ordered by key.</summary>
    IReadOnlyList<IOrderReportSection> Sections { get; }

    /// <summary>Looks up a section by key.</summary>
    /// <param name="key">The section's key. Matched exactly, case-sensitive.</param>
    /// <param name="section">The section, when found.</param>
    /// <returns><see langword="true"/> if a section with that key is registered.</returns>
    bool TryGet(string key, [NotNullWhen(true)] out IOrderReportSection? section);
}
