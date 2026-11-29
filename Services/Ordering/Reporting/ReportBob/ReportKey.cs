namespace OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;

/// <summary>
/// The key of one report section, typed with the data the section produces, so reading it from an
/// <see cref="Dto.OrderReport"/> needs no cast.
/// </summary>
/// <remarks>
/// Each section declares its own as a static <c>ReportKey</c> field, such as <see cref="SalesSection.ReportKey"/>.
/// Two keys are equal when their names are, whatever their type.
/// </remarks>
/// <typeparam name="T">The data the section produces.</typeparam>
public sealed class ReportKey<T> : IEquatable<ReportKey<T>> where T : notnull
{
    /// <summary>Creates a key.</summary>
    /// <param name="name">The section's key, as given to its <see cref="ReportSectionAttribute"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null, empty or whitespace.</exception>
    public ReportKey(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>The section's key, such as <c>sales</c>. Case-sensitive.</summary>
    public string Name { get; }

    /// <inheritdoc/>
    public bool Equals(ReportKey<T>? other) => other is not null && string.Equals(Name, other.Name, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is ReportKey<T> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Name);

    /// <summary>The key's <see cref="Name"/>.</summary>
    public override string ToString() => Name;
}
