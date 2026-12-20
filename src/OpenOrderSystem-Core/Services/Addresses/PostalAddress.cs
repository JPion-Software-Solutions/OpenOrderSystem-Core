// OpenOrderSystem.Core/Services/Addresses/PostalAddress.cs

namespace OpenOrderSystem.Core.Services.Addresses;

/// <summary>
/// A postal address in any supported country. The fields are the same everywhere; what each country uses, requires,
/// calls them and accepts in them comes from its format file (see <see cref="Interfaces.IAddressFormatService"/>).
/// </summary>
/// <param name="Country">ISO 3166-1 alpha-2 code, such as <c>US</c> or <c>CA</c>.</param>
/// <param name="Line1">Street address.</param>
/// <param name="Line2">Suite, unit, floor, etc.</param>
/// <param name="City">City, town or other locality.</param>
/// <param name="Region">State, province or similar, as its code (<c>VT</c>, <c>QC</c>). Empty where a country has none.</param>
/// <param name="PostalCode">ZIP or postal code. Always a string: leading zeros and letters matter.</param>
public record PostalAddress(
    string Country,
    string Line1,
    string? Line2,
    string City,
    string? Region,
    string? PostalCode)
{
    /// <summary>
    /// A copy with whitespace trimmed, empty optional fields set to <c>null</c>, and the country, region and postal
    /// code upper-cased. Validate and store the normalized address.
    /// </summary>
    /// <remarks>
    /// Safe on an address that model binding left incomplete: a missing required field (which can be <c>null</c>
    /// despite its type) becomes an empty string, which validation then reports as required.
    /// </remarks>
    public PostalAddress Normalize() => new(
        (Country ?? "").Trim().ToUpperInvariant(),
        (Line1 ?? "").Trim(),
        Blank(Line2),
        (City ?? "").Trim(),
        Blank(Region)?.ToUpperInvariant(),
        Blank(PostalCode)?.ToUpperInvariant());

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
