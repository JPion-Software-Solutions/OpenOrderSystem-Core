using OpenOrderSystem.Core.Services.__BuilderExtensions;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// Declares a class as an order report section, so <see cref="OrderReportBob.WithAllSections"/> can find it.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="OrderingBuilderExtensions.AddOosOrderingServices"/> finds every non-abstract class with this
/// attribute, creates one with its public parameterless constructor and adds it to the
/// <see cref="IOrderReportSectionCatalog"/>. That instance is what <see cref="OrderReportBob.WithAllSections"/>
/// uses, so the parameterless constructor should give the section's everyday defaults.
/// </para>
/// <para>
/// The class must implement <see cref="IOrderReportSection"/> and have a public parameterless constructor, and
/// the key must be unique, not blank, and equal to the instance's <see cref="IOrderReportSection.Key"/>. Breaking
/// any of these fails startup. The attribute is not inherited.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [ReportSection(KeyName)]
/// public sealed class SalesSection : OrderReportSection&lt;SalesFigures&gt;
/// {
///     public const string KeyName = "sales";
///     public static readonly ReportKey&lt;SalesFigures&gt; ReportKey = new(KeyName);
///     public SalesSection() : base(ReportKey) { }
///     ...
/// }
/// </code>
/// </example>
/// <param name="key">The section's key, such as <c>sales</c>: lowercase, dot-separated.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class ReportSectionAttribute(string key) : Attribute
{
    /// <summary>The section's key, such as <c>sales</c>. Case-sensitive.</summary>
    public string Key { get; } = key;
}
