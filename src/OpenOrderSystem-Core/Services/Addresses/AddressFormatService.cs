// OpenOrderSystem.Core/Services/Addresses/AddressFormatService.cs

using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using OpenOrderSystem.Core.Services.Addresses.Interfaces;
using OpenOrderSystem.Core.Services.UI.Help;

namespace OpenOrderSystem.Core.Services.Addresses;

/// <summary>
/// Address formats and labels embedded in core: every <c>Services/Addresses/Formats/*.address.xml</c> and
/// <c>AddressLabels.*.xml</c> (see the csproj). Read once, when the service is created. A file that can't be read is
/// logged and skipped, so one bad country doesn't take the others down.
/// </summary>
public sealed class AddressFormatService : IAddressFormatService
{
    /// <summary>The manifest resource name prefix address files are embedded under.</summary>
    public const string ResourcePrefix = "OosAddress/";

    private readonly Dictionary<string, AddressFormat> _formats = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _labels = new();

    /// <summary>Loads core's embedded address files.</summary>
    public AddressFormatService(ILogger<AddressFormatService> logger)
        : this(typeof(AddressFormatService).Assembly, logger)
    {
    }

    /// <summary>Loads the address files embedded in <paramref name="assembly"/>.</summary>
    public AddressFormatService(Assembly assembly, ILogger<AddressFormatService> logger)
    {
        foreach (var resource in assembly.GetManifestResourceNames().Order())
        {
            if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal)) continue;
            var file = resource[ResourcePrefix.Length..];

            try
            {
                using var stream = assembly.GetManifestResourceStream(resource)!;
                if (file.EndsWith(".address.xml", StringComparison.OrdinalIgnoreCase))
                {
                    var format = AddressFormatParser.ParseFormat(stream, file);
                    if (!_formats.TryAdd(format.Country, format))
                        logger.LogError("Addresses: {File} defines {Country} a second time. It was ignored.",
                            file, format.Country);
                }
                else if (Path.GetFileName(file).StartsWith("AddressLabels.", StringComparison.OrdinalIgnoreCase))
                {
                    var (language, labels) = AddressFormatParser.ParseLabels(stream, file);
                    if (!_labels.TryAdd(language, labels))
                        logger.LogError("Addresses: {File} defines labels for {Language} a second time. It was ignored.",
                            file, language);
                }
            }
            catch (AddressFormatException ex)
            {
                logger.LogError("Addresses: {Error} The file was skipped.", ex.Message);
            }
        }

        Formats = _formats.Values.OrderBy(f => f.Country, StringComparer.Ordinal).ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<AddressFormat> Formats { get; }

    /// <inheritdoc />
    public AddressFormat? Get(string country) => _formats.GetValueOrDefault(country.Trim());

    /// <inheritdoc />
    public string Label(string key, string? language)
    {
        foreach (var candidate in HelpService.Fallbacks(language))
            if (_labels.TryGetValue(candidate, out var labels) && labels.TryGetValue(key, out var text))
                return text;
        return key;
    }

    /// <inheritdoc />
    public string Message(AddressError error, string country, string? language)
    {
        var key = error.Problem switch
        {
            AddressProblem.UnsupportedCountry => "error.unsupportedCountry",
            AddressProblem.Required => "error.required",
            AddressProblem.Invalid => "error.invalid",
            AddressProblem.UnknownRegion => "error.unknownRegion",
            AddressProblem.NotUsed => "error.notUsed",
            _ => throw new ArgumentOutOfRangeException(nameof(error), error.Problem, null)
        };

        var field = error.Field is { } name
            ? Label(Get(country)?.Field(name)?.LabelKey ?? AddressFormatParser.DefaultLabelKey(name), language)
            : Label("country", language);

        return string.Format(CultureInfo.InvariantCulture, Label(key, language), field);
    }

    /// <inheritdoc />
    public IReadOnlyList<AddressError> Validate(PostalAddress address)
    {
        if (Get(address.Country) is not { } format)
            return [new AddressError(null, AddressProblem.UnsupportedCountry)];

        var errors = new List<AddressError>();
        foreach (var name in Enum.GetValues<AddressFieldName>())
        {
            var value = Value(address, name);
            var field = format.Field(name);

            if (field is null)
            {
                if (!string.IsNullOrWhiteSpace(value)) errors.Add(new AddressError(name, AddressProblem.NotUsed));
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                if (field.Required) errors.Add(new AddressError(name, AddressProblem.Required));
                continue;
            }

            if (name == AddressFieldName.Region && format.Regions.Count > 0
                && format.Regions.All(r => !string.Equals(r.Code, value, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new AddressError(name, AddressProblem.UnknownRegion));
                continue;
            }

            if (field.Pattern is { } pattern && !Matches(pattern, value))
                errors.Add(new AddressError(name, AddressProblem.Invalid));
        }

        return errors;
    }

    private static string? Value(PostalAddress address, AddressFieldName name) => name switch
    {
        AddressFieldName.Line1 => address.Line1,
        AddressFieldName.Line2 => address.Line2,
        AddressFieldName.City => address.City,
        AddressFieldName.Region => address.Region,
        AddressFieldName.PostalCode => address.PostalCode,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
    };

    private static bool Matches(Regex pattern, string value)
    {
        try
        {
            return pattern.IsMatch(value);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
