// OpenOrderSystem.Core/Ui/Validation/PhoneNumberAttribute.cs

using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace OpenOrderSystem.Core.Ui.Validation;

/// <summary>
/// A phone number as people write it: digits with optional spaces, dashes, dots and parentheses, an optional leading
/// <c>+</c>, and an optional extension (<c>x12</c>, <c>ext. 12</c>). The number itself must have 7 to 15 digits (15 is
/// the international maximum). Stricter than <see cref="PhoneAttribute"/>, but not checked against any country's
/// numbering plan. Empty values pass; add <c>[Required]</c> when one is needed.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed partial class PhoneNumberAttribute() : ValidationAttribute("{0} isn't a valid phone number.")
{
    /// <inheritdoc />
    public override bool IsValid(object? value)
    {
        if (value is not string text || string.IsNullOrWhiteSpace(text)) return true;

        var match = Shape().Match(text.Trim());
        if (!match.Success) return false;

        var digits = match.Groups["number"].Value.Count(char.IsAsciiDigit);
        return digits is >= 7 and <= 15;
    }

    [GeneratedRegex(@"^(?<number>\+?[0-9 ().\-]+?)(?:\s*(?:x|ext\.?|extension)\s*[0-9]{1,6})?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Shape();
}
