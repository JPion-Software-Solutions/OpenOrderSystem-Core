using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;

namespace OpenOrderSystem.Core.Services.UI.Terminal;

/// <summary>
/// How one order terminal is set up: which stage chain it shows, how it's laid out and its stage hues. The same
/// model is stored for a unenrolled terminal (in the config store, keyed from a cookie) and, later, for an enrolled device (in the device's config).
/// </summary>
/// <remarks>
/// Validate with <see cref="TerminalConfigValidator"/> before saving. Enums serialize as their names, so stored
/// configs survive members being reordered.
/// </remarks>
public sealed record TerminalConfig
{
    /// <summary>The stage chain shown. A shadow chain is allowed (e.g. a customer pickup board), but shows no actions.</summary>
    public required Guid ChainId { get; init; }

    /// <summary>How the board is arranged.</summary>
    public TerminalLayout Layout { get; init; } = new();

    /// <summary>
    /// Hue overrides by stage ID, in degrees (see <see cref="StageHue"/>). A stage not listed uses its own default
    /// hue (from the stage's metadata, once stages carry one).
    /// </summary>
    public IReadOnlyDictionary<Guid, double> StageHues { get; init; } = new Dictionary<Guid, double>();
    
    /// <summary>
    /// Device Guid of the default printer for this terminal. The printer status widget will
    /// monitor this printer's status and print requests will route here by default.
    /// </summary>
    public Guid? DefaultPrinterId { get; init; }
}

/// <summary>How a terminal board is arranged.</summary>
/// <param name="Orientation">The monitor the board is laid out for, which sets whether stages are columns or rows.</param>
/// <param name="ShowHeader">Whether the board's header bar is shown.</param>
public sealed record TerminalLayout(
    TerminalOrientation Orientation = TerminalOrientation.Landscape,
    bool ShowHeader = true);

/// <summary>
/// The orientation of the monitor a terminal is laid out for. Each orientation gets the layout that uses its shape
/// best: stages side by side on a wide screen, stacked on a tall one. Either still works on the other.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TerminalOrientation>))]
public enum TerminalOrientation
{
    /// <summary>A wide monitor: stages are columns, left to right.</summary>
    Landscape,

    /// <summary>A tall monitor: stages are rows, top to bottom, and the board scrolls.</summary>
    Portrait
}

/// <summary>
/// A stage's color, stored as an OKLCH hue alone: lightness and chroma come from the terminal's stylesheet, so
/// every stage color stays readable against the same text. Being a number, a stored hue can be range-checked
/// and can never carry anything but a color into a page.
/// </summary>
public static class StageHue
{
    /// <summary>Whether <paramref name="hue"/> is a finite number of degrees, 0 up to (not including) 360.</summary>
    public static bool IsValid(double hue) => double.IsFinite(hue) && hue is >= 0 and < 360;

    /// <summary>The CSS value, e.g. <c>145</c> or <c>72.5</c>. Only call on a valid hue.</summary>
    public static string ToCss(double hue) => hue.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// The stage's own hue from its <see cref="OrderStageMetadataKeys.Hue"/> metadata, or <see langword="null"/>
    /// when it has none or what it has isn't a valid hue.
    /// </summary>
    public static double? FromMetadata(OrderStage stage) =>
        stage.Metadata.TryGetValue(OrderStageMetadataKeys.Hue, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetDouble(out var hue)
        && IsValid(hue)
            ? hue
            : null;
}
