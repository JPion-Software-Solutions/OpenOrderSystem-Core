// OpenOrderSystem.Core/Ui/Validation/AddressModelStateExtensions.cs

using Microsoft.AspNetCore.Mvc.ModelBinding;
using OpenOrderSystem.Core.Services.Addresses;
using OpenOrderSystem.Core.Services.Addresses.Interfaces;

namespace OpenOrderSystem.Core.Ui.Validation;

/// <summary>Runs an address's country rules during form validation, which data annotations can't express.</summary>
public static class AddressModelStateExtensions
{
    /// <summary>
    /// Checks <paramref name="address"/> against its country's format and adds a message for each problem under the
    /// matching form field (<c>BusinessAddress.PostalCode</c>), so <c>asp-validation-for</c> shows it.
    /// </summary>
    /// <param name="modelState">The model state to add errors to.</param>
    /// <param name="formats">The address formats.</param>
    /// <param name="address">The address as bound. A <c>null</c> address is left to <c>[Required]</c>.</param>
    /// <param name="prefix">The address property's name in the form, such as <c>BusinessAddress</c>.</param>
    /// <param name="language">The preferred language for messages. Defaults to the request's UI culture.</param>
    /// <returns>
    /// The normalized address, or <c>null</c> when it was missing or has problems. Save the returned address, not the
    /// bound one.
    /// </returns>
    public static PostalAddress? ValidateAddress(this ModelStateDictionary modelState, IAddressFormatService formats,
        PostalAddress? address, string prefix, string? language = null)
    {
        if (address is null) return null;

        language ??= Thread.CurrentThread.CurrentUICulture.Name;
        var normalized = address.Normalize();
        var errors = formats.Validate(normalized);

        foreach (var error in errors)
        {
            var key = $"{prefix}.{error.Field?.ToString() ?? nameof(PostalAddress.Country)}";

            // Binding reports a missing non-nullable field (Line1, City) as "The Line1 field is required.". Replace
            // that with the message that names the field the way the country does.
            modelState[key]?.Errors.Clear();
            modelState.AddModelError(key, formats.Message(error, normalized.Country, language));
        }

        return errors.Count == 0 ? normalized : null;
    }
}
