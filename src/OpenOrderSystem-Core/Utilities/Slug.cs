using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenOrderSystem.Core.Utilities;

public static partial class Slug
{
    public static string From(string text, int maxLength = 40, string fallback = "key")
    {
        // Split accents off letters, so "Café" becomes "cafe"
        var plain = string.Concat(text
            .Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c)
                        != UnicodeCategory.NonSpacingMark));

        var slug = NonSlug().Replace(plain.ToLowerInvariant(), "-").Trim('-');
        if (slug.Length > maxLength) slug = slug[..maxLength].TrimEnd('-');

        return slug.Length > 0 ? slug : fallback;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlug();
}