// OpenOrderSystem.Core/Services/Addresses/AddressFormatParser.cs

using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace OpenOrderSystem.Core.Services.Addresses;

/// <summary>A format or label file that can't be used. The message names the file.</summary>
public sealed class AddressFormatException(string message) : Exception(message);

/// <summary>
/// Reads the address files: one format file per country (<c>US.address.xml</c>) and one label file per language
/// (<c>AddressLabels.en.xml</c>). Format files describe a country and never contain display text in a particular
/// language, apart from proper names; label files hold the words and are chosen by language.
/// </summary>
public static class AddressFormatParser
{
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>Parses a country format file.</summary>
    /// <param name="content">The file.</param>
    /// <param name="file">Where it came from, for error messages.</param>
    /// <exception cref="AddressFormatException">The file isn't a valid format.</exception>
    public static AddressFormat ParseFormat(Stream content, string file)
    {
        var root = Load(content, file, "addressFormat");

        var country = Required(root, "country", file).ToUpperInvariant();
        if (country.Length != 2 || !country.All(char.IsAsciiLetterUpper))
            throw new AddressFormatException($"{file}: country \"{country}\" isn't an ISO 3166-1 alpha-2 code.");

        var fields = new List<AddressField>();
        foreach (var element in root.Elements("field"))
        {
            var nameText = Required(element, "name", file);
            if (!Enum.TryParse<AddressFieldName>(nameText, ignoreCase: true, out var name) || int.TryParse(nameText, out _))
                throw new AddressFormatException($"{file}: unknown field \"{nameText}\".");
            if (fields.Any(f => f.Name == name))
                throw new AddressFormatException($"{file}: field \"{nameText}\" is listed twice.");

            var patternText = (string?)element.Attribute("pattern");
            Regex? pattern = null;
            if (!string.IsNullOrEmpty(patternText))
            {
                try
                {
                    pattern = new Regex(patternText, RegexOptions.CultureInvariant, PatternTimeout);
                }
                catch (ArgumentException ex)
                {
                    throw new AddressFormatException($"{file}: field \"{nameText}\" has an invalid pattern: {ex.Message}");
                }
            }

            fields.Add(new AddressField(
                name,
                (string?)element.Attribute("label") ?? DefaultLabelKey(name),
                (bool?)element.Attribute("required") ?? false,
                pattern,
                (string?)element.Attribute("example")));
        }

        if (fields.All(f => f.Name != AddressFieldName.Line1))
            throw new AddressFormatException($"{file}: every format needs the line1 field.");

        var regions = new List<AddressRegion>();
        foreach (var element in root.Element("regions")?.Elements("region") ?? [])
        {
            var code = Required(element, "code", file).ToUpperInvariant();
            if (regions.Any(r => r.Code == code))
                throw new AddressFormatException($"{file}: region \"{code}\" is listed twice.");
            regions.Add(new AddressRegion(code, Required(element, "name", file)));
        }

        if (regions.Count > 0 && fields.All(f => f.Name != AddressFieldName.Region))
            throw new AddressFormatException($"{file}: lists regions but doesn't use the region field.");

        return new AddressFormat(country, Required(root, "name", file), fields, regions, file);
    }

    /// <summary>Parses a label file.</summary>
    /// <param name="content">The file.</param>
    /// <param name="file">Where it came from, for error messages.</param>
    /// <returns>The file's language (lower case) and its labels by key.</returns>
    /// <exception cref="AddressFormatException">The file isn't a valid label file.</exception>
    public static (string Language, IReadOnlyDictionary<string, string> Labels) ParseLabels(Stream content, string file)
    {
        var root = Load(content, file, "addressLabels");
        var language = Required(root, "lang", file).ToLowerInvariant();

        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in root.Elements("label"))
        {
            var key = Required(element, "key", file);
            var text = element.Value.Trim();
            if (text.Length == 0)
                throw new AddressFormatException($"{file}: label \"{key}\" is empty.");
            if (!labels.TryAdd(key, text))
                throw new AddressFormatException($"{file}: label \"{key}\" is defined twice.");
        }

        return (language, labels);
    }

    /// <summary>The label key a field uses when its format doesn't name one.</summary>
    public static string DefaultLabelKey(AddressFieldName name) => name switch
    {
        AddressFieldName.Line1 => "line1",
        AddressFieldName.Line2 => "line2",
        AddressFieldName.City => "city",
        AddressFieldName.Region => "region",
        AddressFieldName.PostalCode => "postalCode",
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
    };

    private static XElement Load(Stream content, string file, string rootName)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true
        };

        XDocument document;
        try
        {
            using var reader = XmlReader.Create(content, settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new AddressFormatException($"{file}: {ex.Message}");
        }

        var root = document.Root!;
        if (root.Name != rootName)
            throw new AddressFormatException($"{file}: expected <{rootName}>, found <{root.Name}>.");
        return root;
    }

    private static string Required(XElement element, string attribute, string file)
    {
        var value = ((string?)element.Attribute(attribute))?.Trim();
        if (string.IsNullOrEmpty(value))
            throw new AddressFormatException($"{file}: <{element.Name}> needs a {attribute} attribute.");
        return value;
    }
}
