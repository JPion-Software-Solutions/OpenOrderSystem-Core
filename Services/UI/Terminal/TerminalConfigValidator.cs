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
/// since (a stage deleted, a field made private). It drops what no longer applies instead of failing, and only
/// gives up when the chain itself is gone.
/// </para>
/// </remarks>
public class TerminalConfigValidator(IOrderStageService stages)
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

        // A JSON body can send null for any of these, whatever the C# defaults say.
        if (config.Layout is null)
            Add(nameof(TerminalConfig.Layout), "Choose a layout.");
        else if (!Enum.IsDefined(config.Layout.Orientation))
            Add($"{nameof(TerminalConfig.Layout)}.{nameof(TerminalLayout.Orientation)}", "Choose horizontal or vertical.");

        var stageIds = chain?.Stages.Select(s => s.Id).ToHashSet();
        foreach (var (stageId, color) in config.StageColors ?? new Dictionary<Guid, OklchColor>())
        {
            var key = $"{nameof(TerminalConfig.StageColors)}[{stageId}]";
            if (stageIds is not null && !stageIds.Contains(stageId))
                Add(key, "This stage isn't on the chosen chain.");
            if (color is null || !color.IsValid)
                Add(key, $"Colours need lightness 0–1, chroma 0–{OklchColor.MaxChroma}, hue 0–360 and alpha 0–1.");
        }

        const string fieldsKey = nameof(TerminalConfig.CardFields);
        var fields = config.CardFields ?? [];
        if (fields.Count == 0)
            Add(fieldsKey, "Choose at least one card field.");
        if (fields.Any(f => TerminalCardFields.Get(f) is null))
            Add(fieldsKey, "One of the card fields isn't a field the terminal knows.");
        if (fields.Distinct().Count() != fields.Count)
            Add(fieldsKey, "Each card field can only be shown once.");

        var privateFields = fields
            .Select(TerminalCardFields.Get)
            .Where(d => d is { IsPublicSafe: false })
            .Select(d => d!.Label)
            .Distinct()
            .ToList();
        if (config.DisplayOnly && privateFields.Count > 0)
            Add(fieldsKey, $"A display-only terminal is seen by the public, so it can't show: {string.Join(", ", privateFields)}.");

        return errors.ToDictionary(e => e.Key, e => e.Value.ToArray());
    }

    /// <summary>
    /// Loads <paramref name="config"/>'s chain and returns the config with anything that no longer applies
    /// removed: colours for stages no longer on the chain or out of range, unknown or repeated card fields, and
    /// fields a display-only terminal may not show.
    /// </summary>
    /// <returns>The cleaned config and its chain, or <see langword="null"/> if the chain no longer exists.</returns>
    public async Task<ResolvedTerminalConfig?> ResolveAsync(TerminalConfig config)
    {
        var chain = await stages.GetChainViewAsync(config.ChainId);
        if (chain is null)
            return null;

        var stageIds = chain.Stages.Select(s => s.Id).ToHashSet();
        var fields = (config.CardFields ?? [])
            .Where(f => TerminalCardFields.Get(f) is not null)
            .Where(f => !config.DisplayOnly || TerminalCardFields.IsPublicSafe(f))
            .Distinct()
            .ToList();

        var cleaned = config with
        {
            Layout = config.Layout is { } layout && Enum.IsDefined(layout.Orientation) ? layout : new TerminalLayout(),
            StageColors = (config.StageColors ?? new Dictionary<Guid, OklchColor>())
                .Where(c => stageIds.Contains(c.Key) && c.Value is { IsValid: true })
                .ToDictionary(c => c.Key, c => c.Value),
            // Never leave a card blank: the order number is always safe to show.
            CardFields = fields.Count > 0 ? fields : [TerminalCardField.OrderNumber]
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
    /// Whether the terminal may offer order actions at all: not on a display, and not on a shadow chain, where
    /// orders don't move. The user's permissions are checked on top of this.
    /// </summary>
    public bool ActionsAllowed => !Config.DisplayOnly && !Chain.Header.IsShadow;
}
