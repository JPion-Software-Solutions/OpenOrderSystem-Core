// OpenOrderSystem.Core/Services/Addresses/Interfaces/IAddressFormatService.cs

namespace OpenOrderSystem.Core.Services.Addresses.Interfaces;

/// <summary>
/// The supported countries' address formats and the labels for their fields. Formats vary by country, labels by
/// language: a French-speaking user in the US sees a US address with French labels.
/// </summary>
public interface IAddressFormatService
{
    /// <summary>Every supported country, ordered by code.</summary>
    IReadOnlyList<AddressFormat> Formats { get; }

    /// <summary>The country's format, or <c>null</c> when it isn't supported. The code is case-insensitive.</summary>
    AddressFormat? Get(string country);

    /// <summary>
    /// The label for <paramref name="key"/> in the best available language: <c>es-MX</c>, then <c>es</c>, then
    /// <c>en</c>. Falls back to the key itself when no file has it.
    /// </summary>
    string Label(string key, string? language);

    /// <summary>
    /// A message for one validation error, in the best available language, naming the field the way its country does
    /// ("ZIP code is required.").
    /// </summary>
    /// <param name="error">The error, from <see cref="Validate"/>.</param>
    /// <param name="country">The address's country, which decides what the field is called.</param>
    /// <param name="language">The preferred language, as for <see cref="Label"/>.</param>
    string Message(AddressError error, string country, string? language);

    /// <summary>
    /// Checks a normalized address (<see cref="PostalAddress.Normalize"/>) against its country's format. An empty list
    /// means it's valid.
    /// </summary>
    IReadOnlyList<AddressError> Validate(PostalAddress address);
}
