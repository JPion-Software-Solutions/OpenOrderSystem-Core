using System.Globalization;
using System.Text.Json.Serialization;

namespace OpenOrderSystem.Core.Services.UI.Terminal;

/// <summary>
/// How one order terminal is set up: which stage chain it shows, how it's laid out, stage colours and which
/// fields each order card shows. The same model is stored for a guest terminal (in the config store, keyed from
/// a cookie) and, later, for an enrolled device (in the device's config).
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
    /// Colour overrides by stage ID. A stage not listed uses its own default colour (from the stage's metadata,
    /// once stages carry one).
    /// </summary>
    public IReadOnlyDictionary<Guid, OklchColor> StageColors { get; init; } = new Dictionary<Guid, OklchColor>();

    /// <summary>The fields shown on each order card, in display order.</summary>
    public IReadOnlyList<TerminalCardField> CardFields { get; init; } = TerminalCardFields.Defaults;

    /// <summary>
    /// A display, such as a customer pickup board: no actions are offered whatever the user's permissions, and
    /// only fields from <see cref="TerminalCardFields.IsPublicSafe"/> may be shown.
    /// </summary>
    public bool DisplayOnly { get; init; }
}

/// <summary>How a terminal board is arranged.</summary>
/// <param name="Orientation">Whether stages run as columns across the screen or as rows down it.</param>
/// <param name="ShowHeader">Whether the board's header bar is shown.</param>
public sealed record TerminalLayout(
    TerminalOrientation Orientation = TerminalOrientation.Horizontal,
    bool ShowHeader = true);

/// <summary>Which way a terminal's stages run.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TerminalOrientation>))]
public enum TerminalOrientation
{
    /// <summary>Stages are columns, left to right.</summary>
    Horizontal,

    /// <summary>Stages are rows, top to bottom.</summary>
    Vertical
}

/// <summary>
/// A colour in OKLCH. Kept as numbers rather than a CSS string, so a stored value can be range-checked and can
/// never carry anything but a colour into a page.
/// </summary>
/// <param name="Lightness">0 (black) to 1 (white).</param>
/// <param name="Chroma">0 (grey) upwards; <see cref="MaxChroma"/> at most. Displayable colours rarely pass 0.37.</param>
/// <param name="Hue">Degrees, 0 up to (not including) 360.</param>
/// <param name="Alpha">0 (transparent) to 1 (opaque).</param>
public sealed record OklchColor(double Lightness, double Chroma, double Hue, double Alpha = 1)
{
    /// <summary>The highest chroma accepted.</summary>
    public const double MaxChroma = 0.5;

    /// <summary>Whether every component is a finite number in its range.</summary>
    [JsonIgnore]
    public bool IsValid =>
        double.IsFinite(Lightness) && Lightness is >= 0 and <= 1 &&
        double.IsFinite(Chroma) && Chroma is >= 0 and <= MaxChroma &&
        double.IsFinite(Hue) && Hue is >= 0 and < 360 &&
        double.IsFinite(Alpha) && Alpha is >= 0 and <= 1;

    /// <summary>The CSS value, e.g. <c>oklch(0.72 0.15 145 / 1)</c>. Only call on a valid colour.</summary>
    public string ToCss() => string.Create(CultureInfo.InvariantCulture,
        $"oklch({Lightness:0.####} {Chroma:0.####} {Hue:0.##} / {Alpha:0.###})");
}

/// <summary>A field an order card can show.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TerminalCardField>))]
public enum TerminalCardField
{
    OrderNumber,
    CustomerShortName,
    CustomerName,
    TimeSlot,
    StageTimer,
    ItemCount,
    LineItems,
    OrderComments,
    OrderOrigin,
    Subtotal
}

/// <summary>Labels and rules for <see cref="TerminalCardField"/>: the one place that says what each field is.</summary>
public static class TerminalCardFields
{
    /// <summary>One card field's label, help text and whether a public display may show it.</summary>
    public sealed record Descriptor(TerminalCardField Field, string Label, string Description, bool IsPublicSafe);

    /// <summary>Every field, in the order a setup screen should list them.</summary>
    public static IReadOnlyList<Descriptor> All { get; } =
    [
        new(TerminalCardField.OrderNumber, "Order number", "The order's number for the day.", true),
        new(TerminalCardField.CustomerShortName, "Customer short name", "The customer's first name and last initial, such as John S.", true),
        new(TerminalCardField.CustomerName, "Customer name", "The customer's full name.", false),
        new(TerminalCardField.TimeSlot, "Time slot", "When the order is due.", true),
        new(TerminalCardField.StageTimer, "Stage timer", "Time in the current stage, or progress to auto-advance.", true),
        new(TerminalCardField.ItemCount, "Item count", "How many items the order has.", true),
        new(TerminalCardField.LineItems, "Line items", "Each item with its options and comments.", false),
        new(TerminalCardField.OrderComments, "Order comments", "The customer's comments on the order.", false),
        new(TerminalCardField.OrderOrigin, "Order origin", "Where the order came from, such as online or in store.", false),
        new(TerminalCardField.Subtotal, "Subtotal", "The order's subtotal.", false)
    ];

    /// <summary>The fields a new staff terminal starts with.</summary>
    public static IReadOnlyList<TerminalCardField> Defaults { get; } =
    [
        TerminalCardField.OrderNumber,
        TerminalCardField.CustomerName,
        TerminalCardField.TimeSlot,
        TerminalCardField.StageTimer,
        TerminalCardField.LineItems,
        TerminalCardField.OrderComments
    ];

    private static readonly Dictionary<TerminalCardField, Descriptor> _byField = All.ToDictionary(d => d.Field);

    /// <summary>The descriptor for <paramref name="field"/>, or null for a value that isn't a defined field.</summary>
    public static Descriptor? Get(TerminalCardField field) => _byField.GetValueOrDefault(field);

    /// <summary>Whether a display-only terminal, seen by the public, may show <paramref name="field"/>.</summary>
    public static bool IsPublicSafe(TerminalCardField field) => Get(field)?.IsPublicSafe == true;
}
