using OpenOrderSystem.Core.Services.UI.Terminal;

namespace OpenOrderSystem.Core.Ui.Staff.Terminal.Models;

/// <summary>Which kind of terminal a page is rendered for.</summary>
public enum TerminalMode
{
    /// <summary>A signed-in user on a browser that isn't enrolled: settings live in a cookie-keyed guest config.</summary>
    Guest,

    /// <summary>An enrolled device: settings live in the device's config. Not built yet.</summary>
    Device
}

/// <summary>The setup wizard: everything it can offer, and the current settings when editing.</summary>
/// <param name="Chains">Every stage chain with its stages, main chains first.</param>
/// <param name="CardFields">Every card field in display order, with whether a public display may show it.</param>
/// <param name="Current">This browser's current settings, or <see langword="null"/> when setting up from scratch.</param>
/// <param name="Defaults">The settings to start a new setup from, apart from the chain, which the user must pick.</param>
public sealed record TerminalSetupModel(
    IReadOnlyList<SetupChainOption> Chains,
    IReadOnlyList<TerminalCardFields.Descriptor> CardFields,
    TerminalConfig? Current,
    TerminalSetupDefaults Defaults);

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

/// <summary>One stage the wizard can set a colour for.</summary>
/// <param name="DefaultColor">The stage's own colour, used when the terminal doesn't override it. Always null until stages carry one in their metadata.</param>
public sealed record SetupStageOption(
    Guid Id,
    string Name,
    bool IsInitial,
    bool IsTerminal,
    OklchColor? DefaultColor);

/// <summary>Starting values for a new setup.</summary>
public sealed record TerminalSetupDefaults(TerminalLayout Layout, IReadOnlyList<TerminalCardField> CardFields);

/// <summary>Returned when the wizard's settings are saved.</summary>
/// <param name="RedirectUrl">Where to send the browser next.</param>
public sealed record TerminalSetupSaved(string RedirectUrl);

/// <summary>A terminal page: its settings, checked against the chain as it is now.</summary>
/// <param name="Mode">Guest or device.</param>
/// <param name="Config">The settings, with anything stale removed.</param>
/// <param name="ChainName">The chain shown.</param>
/// <param name="IsShadowChain">The chain is a shadow, such as a customer board.</param>
/// <param name="Stages">The chain's stages in chain order, with their colours worked out.</param>
/// <param name="CardFields">The fields each card shows, in order.</param>
/// <param name="ActionsAllowed">
/// Whether this terminal may offer order actions at all: false on a display-only terminal and on a shadow chain.
/// Each action still needs its own permission.
/// </param>
public sealed record TerminalPageModel(
    TerminalMode Mode,
    TerminalConfig Config,
    string ChainName,
    bool IsShadowChain,
    IReadOnlyList<TerminalStageView> Stages,
    IReadOnlyList<TerminalCardFields.Descriptor> CardFields,
    bool ActionsAllowed);

/// <summary>One stage of the terminal's chain, as the page shows it.</summary>
/// <param name="Color">
/// The terminal's override, else the stage's default, as a CSS <c>oklch(...)</c> value; null when neither is set.
/// </param>
/// <param name="IsCollapsed">Hide this stage's orders until the user asks to see them.</param>
/// <param name="PlaysAudibleSound">Play a cue when an order appears in this stage.</param>
public sealed record TerminalStageView(
    Guid Id,
    string Name,
    bool IsInitial,
    bool IsTerminal,
    bool IsCollapsed,
    bool PlaysAudibleSound,
    string? Color);
