using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;

namespace OpenOrderSystem.Core.Services.Ordering.Stages;

/// <summary>
/// The rules every stage chain must follow. Pure: works on loaded entities and touches no database.
/// </summary>
/// <remarks>
/// <para>
/// A chain is a funnel: one way in (the <see cref="OrderStageFlags.IsInitial"/> stage), one way out (the
/// <see cref="OrderStageFlags.IsTerminal"/> stage), and every stage on the single path between them. Chains never
/// branch. A site with differing processes uses several chains, actions or terminals instead.
/// </para>
/// <para>
/// A shadow chain only shortens or relabels its main chain. Each shadow stage rolls up every main stage after the
/// previous shadow stage's anchor, up to and including its own anchor, so every main stage shows up in exactly one
/// shadow stage, and the shadow's terminal stage is anchored on the main chain's terminal stage.
/// </para>
/// </remarks>
public static class OrderStageChainRules
{
    /// <summary>The fewest stages a chain can have, main or shadow.</summary>
    public const int MinStages = 2;

    /// <summary>The most stages a main chain can have, terminal stage included. A shadow chain can't have more
    /// stages than its main chain.</summary>
    /// <remarks>The cap is for staff: every extra stage is one more step to forget to move an order along.</remarks>
    public const int MaxMainStages = 6;

    /// <summary>
    /// Checks one chain.
    /// </summary>
    /// <param name="header">The chain.</param>
    /// <param name="stages">All of the chain's stages, in any order.</param>
    /// <param name="mainHeader">For a shadow chain, the chain it shadows, or <see langword="null"/> if that is missing.
    /// Ignored for a main chain.</param>
    /// <param name="mainStages">For a shadow chain, all of its main chain's stages. Ignored for a main chain.</param>
    /// <returns>Every problem found; empty when the chain is valid.</returns>
    public static IReadOnlyList<OrderStageChainProblem> Check(OrderStageHeader header, IReadOnlyCollection<OrderStage> stages,
        OrderStageHeader? mainHeader = null, IReadOnlyCollection<OrderStage>? mainStages = null)
    {
        var problems = new List<OrderStageChainProblem>();
        void Add(OrderStageChainProblemCode code, string message, Guid? stageId = null)
            => problems.Add(new OrderStageChainProblem(code, message, stageId));

        CheckShape(stages, Add);

        foreach (var stage in stages)
        {
            if (string.IsNullOrWhiteSpace(stage.Name))
                Add(OrderStageChainProblemCode.BlankName, "Give every stage a name.", stage.Id);
        }
        foreach (var duplicate in stages.Where(s => !string.IsNullOrWhiteSpace(s.Name))
                     .GroupBy(s => s.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            Add(OrderStageChainProblemCode.DuplicateName, $"Two stages are named '{duplicate.Key}'. Give each stage its own name.",
                duplicate.Skip(1).First().Id);

        if (header.IsShadow)
            CheckShadow(stages, mainHeader, mainStages ?? [], Add);
        else
            CheckMain(stages, Add);

        return problems;
    }

    /// <summary>
    /// The chain's stages in order from the initial stage, following next-stage links. Stops at the end of the
    /// chain, on a loop, or on a link that leaves the chain. Starts at the first stage with no previous stage when
    /// no stage is flagged initial.
    /// </summary>
    internal static List<OrderStage> Walk(IEnumerable<OrderStage> chainStages)
    {
        var all = chainStages.ToList();
        var byId = all.ToDictionary(s => s.Id);
        var start = all.FirstOrDefault(s => s.Flags.HasFlag(OrderStageFlags.IsInitial))
                    ?? all.FirstOrDefault(s => s.PreviousStageId is null);

        var ordered = new List<OrderStage>();
        var seen = new HashSet<Guid>();
        for (var stage = start; stage is not null && seen.Add(stage.Id);
             stage = stage.NextStageId is { } next ? byId.GetValueOrDefault(next) : null)
            ordered.Add(stage);
        return ordered;
    }

    private static void CheckShape(IReadOnlyCollection<OrderStage> stages, Action<OrderStageChainProblemCode, string, Guid?> add)
    {
        if (stages.Count < MinStages)
            add(OrderStageChainProblemCode.TooFewStages, $"A chain needs at least {MinStages} stages: one where orders start and one where they finish.", null);

        var initial = stages.Where(s => s.Flags.HasFlag(OrderStageFlags.IsInitial)).ToList();
        var terminal = stages.Where(s => s.Flags.HasFlag(OrderStageFlags.IsTerminal)).ToList();
        if (initial.Count != 1)
            add(OrderStageChainProblemCode.InitialStageCount, $"A chain needs exactly one first stage; this one has {initial.Count}.", null);
        if (terminal.Count != 1)
            add(OrderStageChainProblemCode.TerminalStageCount, $"A chain needs exactly one last stage; this one has {terminal.Count}.", null);
        foreach (var both in initial.Intersect(terminal))
            add(OrderStageChainProblemCode.InitialIsTerminal, $"'{both.Name}' can't be both the first and the last stage.", both.Id);

        var byId = stages.ToDictionary(s => s.Id);
        var linksBroken = false;
        foreach (var stage in stages)
        {
            if (stage.Flags.HasFlag(OrderStageFlags.IsInitial) && stage.PreviousStageId is not null)
                Broken(stage, "is the first stage but has a stage before it");
            if (stage.Flags.HasFlag(OrderStageFlags.IsTerminal) && stage.NextStageId is not null)
                Broken(stage, "is the last stage but has a stage after it");

            if (stage.NextStageId is { } nextId)
            {
                if (!byId.TryGetValue(nextId, out var next))
                    Broken(stage, "links to a next stage outside its chain");
                else if (next.PreviousStageId != stage.Id)
                    Broken(stage, $"links to '{next.Name}', which doesn't link back");
            }
            if (stage.PreviousStageId is { } previousId)
            {
                if (!byId.TryGetValue(previousId, out var previous))
                    Broken(stage, "links to a previous stage outside its chain");
                else if (previous.NextStageId != stage.Id)
                    Broken(stage, $"links back to '{previous.Name}', which doesn't link to it");
            }
        }

        // A single path from the one initial stage to the one terminal stage, through every stage.
        if (linksBroken || initial.Count != 1 || terminal.Count != 1)
            return;
        var path = Walk(stages);
        if (path.Count != stages.Count || path[^1].Id != terminal[0].Id)
            add(OrderStageChainProblemCode.NotOnePath,
                "The stages don't form one path from the first stage to the last: some are cut off or loop back.", null);

        void Broken(OrderStage stage, string what)
        {
            linksBroken = true;
            add(OrderStageChainProblemCode.BrokenLink, $"'{stage.Name}' {what}.", stage.Id);
        }
    }

    private static void CheckMain(IReadOnlyCollection<OrderStage> stages, Action<OrderStageChainProblemCode, string, Guid?> add)
    {
        if (stages.Count > MaxMainStages)
            add(OrderStageChainProblemCode.TooManyStages, $"A chain can have at most {MaxMainStages} stages; this one has {stages.Count}.", null);

        foreach (var stage in stages)
        {
            if (stage.ShadowAnchorStageId is not null)
                add(OrderStageChainProblemCode.AnchorOnMainChain, $"'{stage.Name}' is on a main chain, so it can't be anchored to another stage.", stage.Id);
            if (stage.AutoCompleteTime is { } minutes && minutes <= 0)
                add(OrderStageChainProblemCode.InvalidAutoAdvance, $"'{stage.Name}' must auto-advance after more than 0 minutes, or not at all.", stage.Id);
            if (stage.AutoCompleteTime is not null && stage.Flags.HasFlag(OrderStageFlags.IsTerminal))
                add(OrderStageChainProblemCode.InvalidAutoAdvance, $"'{stage.Name}' is the last stage, so it has nothing to auto-advance to.", stage.Id);
        }
    }

    private static void CheckShadow(IReadOnlyCollection<OrderStage> stages, OrderStageHeader? mainHeader,
        IReadOnlyCollection<OrderStage> mainStages, Action<OrderStageChainProblemCode, string, Guid?> add)
    {
        if (mainHeader is null)
        {
            add(OrderStageChainProblemCode.MainChainMissing, "The chain this one shadows doesn't exist.", null);
            return;
        }
        if (mainHeader.IsShadow)
        {
            add(OrderStageChainProblemCode.ShadowOfShadow, $"'{mainHeader.Name}' is a shadow chain itself, and shadows can only shadow a main chain.", null);
            return;
        }
        if (stages.Count > mainStages.Count)
            add(OrderStageChainProblemCode.TooManyStages,
                $"A shadow chain can't have more stages than '{mainHeader.Name}', which has {mainStages.Count}.", null);

        var mainOrder = Walk(mainStages).Select((s, i) => (s.Id, i)).ToDictionary(p => p.Id, p => p.i);
        var seenAnchors = new HashSet<Guid>();
        var anchorsValid = true;
        foreach (var stage in stages)
        {
            if (stage.ShadowAnchorStageId is not { } anchorId)
            {
                anchorsValid = false;
                add(OrderStageChainProblemCode.MissingAnchor, $"Choose the last stage of '{mainHeader.Name}' that '{stage.Name}' shows.", stage.Id);
            }
            else if (!mainOrder.ContainsKey(anchorId))
            {
                anchorsValid = false;
                add(OrderStageChainProblemCode.AnchorNotOnMainChain, $"'{stage.Name}' is anchored to a stage that isn't on '{mainHeader.Name}'.", stage.Id);
            }
            else if (!seenAnchors.Add(anchorId))
            {
                anchorsValid = false;
                add(OrderStageChainProblemCode.DuplicateAnchor, $"'{stage.Name}' is anchored to the same stage as another stage.", stage.Id);
            }
        }

        // Order and coverage need a sound shadow path to compare against the main chain.
        if (!anchorsValid || mainOrder.Count == 0)
            return;
        var path = Walk(stages);
        if (path.Count != stages.Count)
            return;

        for (var i = 1; i < path.Count; i++)
        {
            if (mainOrder[path[i].ShadowAnchorStageId!.Value] < mainOrder[path[i - 1].ShadowAnchorStageId!.Value])
                add(OrderStageChainProblemCode.AnchorsOutOfOrder,
                    $"'{path[i].Name}' comes after '{path[i - 1].Name}', so it must be anchored to a later stage of '{mainHeader.Name}'.", path[i].Id);
        }

        var mainTerminal = mainStages.FirstOrDefault(s => s.Flags.HasFlag(OrderStageFlags.IsTerminal));
        if (mainTerminal is not null && path[^1].ShadowAnchorStageId != mainTerminal.Id)
            add(OrderStageChainProblemCode.TerminalNotCovered,
                $"The last stage, '{path[^1].Name}', must be anchored to '{mainTerminal.Name}', the last stage of '{mainHeader.Name}', so every order shows up.",
                path[^1].Id);
    }
}

/// <summary>
/// One way a stage chain breaks <see cref="OrderStageChainRules"/>, or one reason a change to it was refused.
/// </summary>
/// <param name="Code">What is wrong.</param>
/// <param name="Message">A sentence for staff that says what is wrong and, where it can, how to fix it.</param>
/// <param name="StageId">The stage with the problem, or <see langword="null"/> when it's the chain as a whole.</param>
public sealed record OrderStageChainProblem(OrderStageChainProblemCode Code, string Message, Guid? StageId = null);

/// <summary>What is wrong with a stage chain.</summary>
public enum OrderStageChainProblemCode
{
    /// <summary>Fewer than <see cref="OrderStageChainRules.MinStages"/> stages.</summary>
    TooFewStages,

    /// <summary>More than <see cref="OrderStageChainRules.MaxMainStages"/> stages, or a shadow with more stages than its main chain.</summary>
    TooManyStages,

    /// <summary>Not exactly one stage flagged <see cref="OrderStageFlags.IsInitial"/>.</summary>
    InitialStageCount,

    /// <summary>Not exactly one stage flagged <see cref="OrderStageFlags.IsTerminal"/>.</summary>
    TerminalStageCount,

    /// <summary>One stage is flagged both initial and terminal.</summary>
    InitialIsTerminal,

    /// <summary>A previous/next link that leaves the chain, doesn't link back, or continues past an end.</summary>
    BrokenLink,

    /// <summary>The links don't form one path from the initial stage through every stage to the terminal stage.</summary>
    NotOnePath,

    /// <summary>A stage name is blank.</summary>
    BlankName,

    /// <summary>Two stages share a name (case and surrounding spaces ignored).</summary>
    DuplicateName,

    /// <summary>A main-chain stage has a shadow anchor.</summary>
    AnchorOnMainChain,

    /// <summary>An auto-advance time of 0 minutes or less, or one on the terminal stage.</summary>
    InvalidAutoAdvance,

    /// <summary>A shadow chain's main chain doesn't exist.</summary>
    MainChainMissing,

    /// <summary>A shadow chain shadows another shadow chain.</summary>
    ShadowOfShadow,

    /// <summary>A shadow stage has no anchor.</summary>
    MissingAnchor,

    /// <summary>A shadow stage is anchored to a stage that isn't on its main chain.</summary>
    AnchorNotOnMainChain,

    /// <summary>Two shadow stages share an anchor.</summary>
    DuplicateAnchor,

    /// <summary>A shadow stage is anchored before (or on) the previous shadow stage's anchor.</summary>
    AnchorsOutOfOrder,

    /// <summary>A shadow chain's terminal stage isn't anchored to its main chain's terminal stage.</summary>
    TerminalNotCovered,

    /// <summary>Editing: the chain or a stage being removed is protected.</summary>
    Protected,

    /// <summary>Editing: a stage being removed has orders on it or queued to enter it.</summary>
    StageInUse,

    /// <summary>Editing: the change would break a shadow of this chain, or a main chain with shadows was to be deleted.</summary>
    BreaksShadow,

    /// <summary>Editing: the draft itself is malformed (an unknown stage, a stage listed twice, a chain changing kind).</summary>
    InvalidDraft
}
