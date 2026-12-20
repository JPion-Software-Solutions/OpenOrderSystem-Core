// OpenOrderSystem.Core/Services/Addresses/AddressFormat.cs

using System.Text.RegularExpressions;

namespace OpenOrderSystem.Core.Services.Addresses;

/// <summary>The fields of <see cref="PostalAddress"/> a format can use, by their name in format files.</summary>
public enum AddressFieldName
{
    Line1,
    Line2,
    City,
    Region,
    PostalCode
}

/// <summary>How one country writes addresses, read from its format file.</summary>
/// <param name="Country">ISO 3166-1 alpha-2 code.</param>
/// <param name="Name">The country's name in English, for logs and as a fallback label.</param>
/// <param name="Fields">The fields the country uses, in the order they are shown. Fields not listed are not used.</param>
/// <param name="Regions">The valid regions, in display order. Empty when the region is free text or not used.</param>
/// <param name="File">Where the format came from, for error messages.</param>
public sealed record AddressFormat(
    string Country,
    string Name,
    IReadOnlyList<AddressField> Fields,
    IReadOnlyList<AddressRegion> Regions,
    string File)
{
    /// <summary>The field, or <c>null</c> when the country doesn't use it.</summary>
    public AddressField? Field(AddressFieldName name) => Fields.FirstOrDefault(f => f.Name == name);
}

/// <summary>One field of an <see cref="AddressFormat"/>.</summary>
/// <param name="Name">Which address field this is.</param>
/// <param name="LabelKey">
/// The key of its label in the label files (<c>state</c>, <c>province</c>, <c>zip</c>), so the same field can be
/// called different things in different countries.
/// </param>
/// <param name="Required">Whether the field must be filled in.</param>
/// <param name="Pattern">What a value must match, if anything. Matched against the normalized value.</param>
/// <param name="Example">A sample value, for placeholders.</param>
public sealed record AddressField(
    AddressFieldName Name,
    string LabelKey,
    bool Required,
    Regex? Pattern,
    string? Example);

/// <summary>A state, province or similar.</summary>
/// <param name="Code">The code stored in <see cref="PostalAddress.Region"/>, such as <c>VT</c>.</param>
/// <param name="Name">The name shown, such as <c>Vermont</c>.</param>
public sealed record AddressRegion(string Code, string Name);

/// <summary>Why a field of an address is invalid. The UI turns these into localized messages.</summary>
public enum AddressProblem
{
    /// <summary>No format exists for the country.</summary>
    UnsupportedCountry,

    /// <summary>The field is required and empty.</summary>
    Required,

    /// <summary>The field doesn't match the country's pattern.</summary>
    Invalid,

    /// <summary>The region isn't one of the country's regions.</summary>
    UnknownRegion,

    /// <summary>The field has a value but the country doesn't use it.</summary>
    NotUsed
}

/// <summary>One problem with an address.</summary>
/// <param name="Field">The field, or <c>null</c> for the country itself.</param>
/// <param name="Problem">What's wrong.</param>
public sealed record AddressError(AddressFieldName? Field, AddressProblem Problem);
