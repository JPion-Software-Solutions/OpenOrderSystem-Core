using System.Diagnostics.CodeAnalysis;
using OpenOrderSystem.Core.Services.__BuilderExtensions;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting;

/// <summary>
/// The in-memory <see cref="IOrderReportSectionCatalog"/>, built once by
/// <see cref="OrderingBuilderExtensions.AddOosOrderingServices"/> from the sections found in the loaded
/// assemblies. Read-only.
/// </summary>
public sealed class OrderReportSectionCatalog : IOrderReportSectionCatalog
{
    private readonly Dictionary<string, IOrderReportSection> _byKey;

    /// <summary>Creates the catalog.</summary>
    /// <param name="sections">The sections. Keys must be unique.</param>
    /// <exception cref="ArgumentException">Two sections share a key.</exception>
    public OrderReportSectionCatalog(IEnumerable<IOrderReportSection> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        _byKey = new Dictionary<string, IOrderReportSection>(StringComparer.Ordinal);
        foreach (var section in sections)
        {
            if (!_byKey.TryAdd(section.Key, section))
                throw new ArgumentException($"Report section key \"{section.Key}\" is used by both {_byKey[section.Key].GetType().Name} and {section.GetType().Name}.", nameof(sections));
        }

        Sections = _byKey.Values.OrderBy(s => s.Key, StringComparer.Ordinal).ToArray();
    }

    /// <inheritdoc/>
    public IReadOnlyList<IOrderReportSection> Sections { get; }

    /// <inheritdoc/>
    public bool TryGet(string key, [NotNullWhen(true)] out IOrderReportSection? section) =>
        _byKey.TryGetValue(key, out section);
}
