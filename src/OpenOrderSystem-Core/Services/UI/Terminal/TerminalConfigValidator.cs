using OpenOrderSystem.Core.Services.Devices;
using OpenOrderSystem.Core.Services.Ordering.Stages;
using OpenOrderSystem.Core.Services.Ordering.Stages.Interfaces;

namespace OpenOrderSystem.Core.Services.UI.Terminal;

/// <summary>
/// Checks <see cref="TerminalConfig"/>s against the stage chains that exist now. Scoped.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="ValidateAsync"/> is strict and is for saving: every problem is reported, keyed by the property
/// that has it, ready for <c>ModelState</c>.
/// </para>
/// <para>
/// <see cref="ResolveAsync"/> is lenient and is for loading a config saved earlier, which may have gone stale
/// since (a stage deleted or moved to another chain, a printer removed). It drops what no longer applies instead of failing, and only
/// gives up when the chain itself is gone.
/// </para>
/// </remarks>
public class TerminalConfigValidator(IOrderStageService stages, PrinterDirectory printers)
{
    /// <summary>Every problem with <paramref name="config"/>, keyed by property path. Empty when it is valid.</summary>
    public async Task<IReadOnlyDictionary<string, string[]>> ValidateAsync(TerminalConfig config)
    {
        var errors = new Dictionary<string, List<string>>();
        void Add(string key, string message)
        {
            if (!errors.TryGetValue(key, out var list))
                errors[key] = list = [];
            list.Add(message);
        }

        var chain = await stages.GetChainViewAsync(config.ChainId);
        if (chain is null)
            Add(nameof(TerminalConfig.ChainId), "Choose a stage chain that exists.");
        else if (!chain.IsValid)
            Add(nameof(TerminalConfig.ChainId), $"'{chain.Header.Name}' isn't set up correctly: {chain.Problems[0].Message}");

        // A JSON body can send null for any of these, whatever the C# defaults say.
        if (config.Layout is null)
            Add(nameof(TerminalConfig.Layout), "Choose a layout.");
        else if (!Enum.IsDefined(config.Layout.Orientation))
            Add($"{nameof(TerminalConfig.Layout)}.{nameof(TerminalLayout.Orientation)}", "Choose landscape or portrait.");

        var stageIds = chain?.Stages.Select(s => s.Id).ToHashSet();
        foreach (var (stageId, hue) in config.StageHues ?? new Dictionary<Guid, double>())
        {
            var key = $"{nameof(TerminalConfig.StageHues)}[{stageId}]";
            if (stageIds is not null && !stageIds.Contains(stageId))
                Add(key, "This stage isn't on the chosen chain.");
            if (!StageHue.IsValid(hue))
                Add(key, "Choose a hue from 0 up to 360.");
        }

        if (config.DefaultPrinterId is { } printerId && !await printers.ExistsAsync(printerId))
            Add(nameof(TerminalConfig.DefaultPrinterId), "Choose a printer that's set up, or no default printer.");

        return errors.ToDictionary(e => e.Key, e => e.Value.ToArray());
    }

    /// <summary>
    /// Loads <paramref name="config"/>'s chain and returns the config with anything that no longer applies
    /// removed: hues for stages no longer on the chain or out of range, a layout that isn't valid, and a default
    /// printer that's no longer registered.
    /// </summary>
    /// <returns>The cleaned config and its chain, or <see langword="null"/> if the chain no longer exists.</returns>
    public async Task<ResolvedTerminalConfig?> ResolveAsync(TerminalConfig config)
    {
        var chain = await stages.GetChainViewAsync(config.ChainId);
        if (chain is null)
            return null;

        var stageIds = chain.Stages.Select(s => s.Id).ToHashSet();

        var cleaned = config with
        {
            Layout = config.Layout is { } layout && Enum.IsDefined(layout.Orientation) ? layout : new TerminalLayout(),
            StageHues = (config.StageHues ?? new Dictionary<Guid, double>())
                .Where(h => stageIds.Contains(h.Key) && StageHue.IsValid(h.Value))
                .ToDictionary(h => h.Key, h => h.Value),
            DefaultPrinterId = config.DefaultPrinterId is { } printerId && await printers.ExistsAsync(printerId)
                ? printerId
                : null
        };

        return new ResolvedTerminalConfig(cleaned, chain);
    }
}

/// <summary>A terminal config checked against its chain, with the chain as it is now.</summary>
/// <param name="Config">The config, with anything stale removed.</param>
/// <param name="Chain">The chain it shows, stages in chain order.</param>
public sealed record ResolvedTerminalConfig(TerminalConfig Config, OrderStageChainView Chain)
{
    /// <summary>
    /// Whether the terminal may offer order actions at all: not on a shadow chain, where orders don't move. The
    /// user's permissions are checked on top of this.
    /// </summary>
    public bool ActionsAllowed => !Chain.Header.IsShadow;
}
