using System.Text.Json.Serialization;
using OpenOrderSystem.Core.Services.UI.Terminal;

namespace OpenOrderSystem.Core.Ui.Staff.Terminal.Models;

/// <summary>Which kind of terminal a page is rendered for.</summary>
public enum TerminalMode
{
    /// <summary>
    /// A browser that isn't an enrolled device. Works like an enrolled terminal, but its settings live in the config
    /// store, found through a cookie, and it doesn't count towards the system being ready to accept orders.
    /// </summary>
    Unenrolled,

    /// <summary>An enrolled device: settings live in the device's config. Not built yet.</summary>
    Enrolled
}

/// <summary>The setup wizard: everything it can offer, and the current settings when editing.</summary>
/// <param name="Chains">Every stage chain with its stages, main chains first.</param>
/// <param name="Current">This browser's current settings, or <see langword="null"/> when setting up from scratch.</param>
/// <param name="Defaults">The settings to start a new setup from, apart from the chain, which the user must pick.</param>
/// <param name="Printers">Every registered printer, for the default printer. Empty when none are set up.</param>
public sealed record TerminalSetupModel(
    IReadOnlyList<SetupChainOption> Chains,
    TerminalConfig? Current,
    TerminalSetupDefaults Defaults,
    IReadOnlyList<SetupPrinterOption> Printers);

/// <summary>One stage chain the wizard can offer.</summary>
/// <param name="IsShadow">
/// A shadow chain, such as a customer board. Orders don't move on one, so a terminal showing it offers no actions.
/// </param>
/// <param name="Stages">The chain's stages in chain order.</param>
public sealed record SetupChainOption(
    Guid Id,
    string Name,
    string Description,
    bool IsShadow,
    IReadOnlyList<SetupStageOption> Stages);

/// <summary>One stage the wizard can set a hue for.</summary>
/// <param name="DefaultHue">The stage's own hue in degrees, used when the terminal doesn't override it. Always null until stages carry one in their metadata.</param>
public sealed record SetupStageOption(
    Guid Id,
    string Name,
    bool IsInitial,
    bool IsTerminal,
    double? DefaultHue);

/// <summary>A printer the wizard can offer as the terminal's default.</summary>
public sealed record SetupPrinterOption(Guid Id, string Name);

/// <summary>Starting values for a new setup.</summary>
public sealed record TerminalSetupDefaults(TerminalLayout Layout);

/// <summary>Returned when the wizard's settings are saved.</summary>
/// <param name="RedirectUrl">Where to send the browser next.</param>
public sealed record TerminalSetupSaved(string RedirectUrl);

/// <summary>A terminal page: its settings, checked against the chain as it is now, and the orders on it.</summary>
/// <remarks>
/// The page serializes this model for its scripts (<c>#terminal_settings</c>). Orders and the queue are left out of
/// that with <see cref="JsonIgnoreAttribute"/>: they are rendered once, on page load, and live updates will come from
/// the API, not from here.
/// </remarks>
/// <param name="Mode">Unenrolled or enrolled.</param>
/// <param name="Config">The settings, with anything stale removed.</param>
/// <param name="ChainName">The chain shown.</param>
/// <param name="IsShadowChain">The chain is a shadow, such as a customer board.</param>
/// <param name="Stages">The chain's stages in chain order, with their hues worked out.</param>
/// <param name="ActionsAllowed">
/// Whether this terminal may offer order actions at all: false on a shadow chain.
/// Each action still needs its own permission.
/// </param>
/// <param name="Queue">The orders waiting for their slot, for the header. Null when the header is hidden.</param>
/// <param name="TickIntervalSeconds">
/// How often the ordering job runs. It moves orders up to this early, so countdowns show "Soon" for this long rather
/// than a time the order may not wait for.
/// </param>
public sealed record TerminalPageModel(
    TerminalMode Mode,
    TerminalConfig Config,
    string ChainName,
    bool IsShadowChain,
    IReadOnlyList<TerminalStageView> Stages,
    bool ActionsAllowed,
    [property: JsonIgnore] TerminalQueueView? Queue,
    int TickIntervalSeconds);

/// <summary>One stage of the terminal's chain, as the page shows it.</summary>
/// <param name="Hue">
/// The terminal's override, else the stage's default, as a CSS number of degrees; null when neither is set.
/// </param>
/// <param name="IsCollapsed">Hide this stage's orders until the user asks to see them.</param>
/// <param name="PlaysAudibleSound">Play a cue when an order appears in this stage.</param>
/// <param name="Orders">
/// The stage's orders, by time slot and then order number. In the terminal stage, only orders completed today.
/// </param>
public sealed record TerminalStageView(
    Guid Id,
    string Name,
    bool IsInitial,
    bool IsTerminal,
    bool IsCollapsed,
    bool PlaysAudibleSound,
    string? Hue,
    [property: JsonIgnore] IReadOnlyList<TerminalOrderCard> Orders);

/// <summary>One order card.</summary>
/// <param name="OrderNumber">The plain order number staff see.</param>
/// <param name="CustomerName">The customer's first name and last initial, or null when the order has no customer.</param>
/// <param name="DueAt">The pickup slot, in the store's time zone.</param>
/// <param name="Origin">Where the order came from, for display (<c>Online</c>).</param>
/// <param name="StageEnteredAt">When the order entered its stage, for the time-in-stage timer.</param>
/// <param name="AdvancesAt">When the order moves on by itself, or null when staff move it.</param>
/// <param name="Lines">The order's lines.</param>
/// <param name="Comment">The comments on the order as a whole.</param>
public sealed record TerminalOrderCard(
    Guid Id,
    int OrderNumber,
    string? CustomerName,
    DateTimeOffset DueAt,
    string Origin,
    DateTimeOffset? StageEnteredAt,
    DateTimeOffset? AdvancesAt,
    IReadOnlyList<TerminalOrderLine> Lines,
    string? Comment);

/// <summary>One line on an order card.</summary>
/// <param name="Name">The product, with its variant when that says something (<c>Pizza (Large)</c>).</param>
/// <param name="Changes">
/// What the customer changed from the product as it comes: <c>Add bacon</c>, <c>No onions</c>. Options included by
/// default aren't listed.
/// </param>
/// <param name="Comment">The comments on this line.</param>
public sealed record TerminalOrderLine(int Quantity, string Name, IReadOnlyList<string> Changes, string? Comment);

/// <summary>The orders waiting for their slot, as the header's queue strip shows them.</summary>
/// <param name="QueuedCount">Every queued order for this chain, including ones beyond the slots shown.</param>
/// <param name="NextDropAt">When the next queued order is promoted into its stage, or null when none are waiting.</param>
/// <param name="Slots">The upcoming slots, soonest first.</param>
public sealed record TerminalQueueView(int QueuedCount, DateTimeOffset? NextDropAt, IReadOnlyList<TerminalQueueSlot> Slots);

/// <summary>One upcoming slot on the queue strip.</summary>
/// <param name="Time">The slot's start, in the store's time zone.</param>
/// <param name="Queued">Queued orders for this slot.</param>
/// <param name="Capacity">The slot's capacity.</param>
/// <param name="IsNext">This slot holds the next order to be promoted.</param>
public sealed record TerminalQueueSlot(DateTimeOffset Time, int Queued, int Capacity, bool IsNext);
