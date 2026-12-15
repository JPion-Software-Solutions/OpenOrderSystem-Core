using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Stages.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Stages;

/// <summary>
/// Default scoped implementation of <see cref="IOrderStageChainEditor"/>.
/// </summary>
/// <remarks>
/// Stage links are one-to-one foreign keys with unique indexes, so relinking in a single save can collide
/// (and EF can't insert rows that already point at each other). Every save therefore runs in a transaction in
/// two steps: first every link in the chain is cleared and new stages are inserted unlinked, then removed stages
/// are deleted and the final links are set.
/// </remarks>
public class OrderStageChainEditor(IDbContextFactory<OosDbContext> contextFactory, ILogger<OrderStageChainEditor> logger)
    : IOrderStageChainEditor
{
    /// <inheritdoc/>
    public async Task<OrderStageChainEditResult> SaveChainAsync(OrderStageChainDraft draft)
    {
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync();
            var problems = new List<OrderStageChainProblem>();

            OrderStageHeader header;
            List<OrderStage> existing;
            if (draft.HeaderId is { } headerId)
            {
                var found = await db.OrderStageHeaders.FirstOrDefaultAsync(h => h.Id == headerId);
                if (found is null)
                    return new OrderStageChainEditResult(OrderStageChainEditStatus.NotFound, headerId, []);
                header = found;
                if (header.ShadowOfHeaderId != draft.ShadowOfHeaderId)
                    return Invalid(header.Id, new OrderStageChainProblem(OrderStageChainProblemCode.InvalidDraft,
                        "A chain can't change between main and shadow, or move to another main chain. Create a new chain instead."));
                existing = await db.OrderStages.Where(s => s.HeaderId == headerId).ToListAsync();
            }
            else
            {
                header = new OrderStageHeader { ShadowOfHeaderId = draft.ShadowOfHeaderId };
                existing = [];
            }

            OrderStageHeader? mainHeader = null;
            List<OrderStage> mainStages = [];
            if (draft.ShadowOfHeaderId is { } mainId)
            {
                mainHeader = await db.OrderStageHeaders.FirstOrDefaultAsync(h => h.Id == mainId);
                mainStages = await db.OrderStages.Where(s => s.HeaderId == mainId).ToListAsync();
            }

            // The shadows this change must not break, judged before anything is changed in memory.
            var shadows = new List<(OrderStageHeader Shadow, List<OrderStage> Stages)>();
            if (!header.IsShadow && draft.HeaderId is not null)
            {
                foreach (var shadow in await db.OrderStageHeaders.Where(h => h.ShadowOfHeaderId == header.Id).ToListAsync())
                {
                    var shadowStages = await db.OrderStages.Where(s => s.HeaderId == shadow.Id).ToListAsync();
                    if (OrderStageChainRules.Check(shadow, shadowStages, header, existing).Count == 0)
                        shadows.Add((shadow, shadowStages));
                }
            }

            if (string.IsNullOrWhiteSpace(draft.Name))
                problems.Add(new OrderStageChainProblem(OrderStageChainProblemCode.BlankName, "Give the chain a name."));

            var byId = existing.ToDictionary(s => s.Id);
            var listed = new HashSet<Guid>();
            foreach (var stageId in draft.Stages.Select(s => s.Id).OfType<Guid>())
            {
                if (!byId.ContainsKey(stageId))
                    problems.Add(new OrderStageChainProblem(OrderStageChainProblemCode.InvalidDraft, "A stage in the list isn't on this chain.", stageId));
                else if (!listed.Add(stageId))
                    problems.Add(new OrderStageChainProblem(OrderStageChainProblemCode.InvalidDraft, "A stage is listed twice.", stageId));
            }
            if (problems.Count > 0)
                return Invalid(draft.HeaderId, problems.ToArray());

            header.Name = draft.Name.Trim();
            header.Description = draft.Description.Trim();

            var stages = draft.Stages.Select(d => Apply(d, d.Id is { } id ? byId[id] : new OrderStage { HeaderId = header.Id }, header.IsShadow)).ToList();
            var links = Link(stages);
            var removed = existing.Where(s => !listed.Contains(s.Id)).ToList();

            problems.AddRange(await RemovalProblemsAsync(db, removed));
            problems.AddRange(OrderStageChainRules.Check(header, stages, mainHeader, mainStages));
            foreach (var (shadow, shadowStages) in shadows)
            {
                var broken = OrderStageChainRules.Check(shadow, shadowStages, header, stages);
                if (broken.Count > 0)
                    problems.Add(new OrderStageChainProblem(OrderStageChainProblemCode.BreaksShadow,
                        $"This would break the shadow chain '{shadow.Name}': {broken[0].Message} Change '{shadow.Name}' first."));
            }
            if (problems.Count > 0)
                return Invalid(draft.HeaderId, problems.ToArray());

            await using var transaction = await db.Database.BeginTransactionAsync();
            if (draft.HeaderId is null)
                db.OrderStageHeaders.Add(header);
            foreach (var stage in existing.Concat(stages))
                (stage.PreviousStageId, stage.NextStageId) = (null, null);
            db.OrderStages.AddRange(stages.Where(s => !byId.ContainsKey(s.Id)));
            await db.SaveChangesAsync();

            db.OrderStages.RemoveRange(removed);
            foreach (var stage in stages)
                (stage.PreviousStageId, stage.NextStageId) = links[stage.Id];
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return new OrderStageChainEditResult(OrderStageChainEditStatus.Success, header.Id, []);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Saving stage chain '{HeaderId}' failed.", draft.HeaderId);
            return new OrderStageChainEditResult(OrderStageChainEditStatus.StorageError, draft.HeaderId, [],
                "The chain or its orders changed while it was being saved. Please retry.");
        }
    }

    /// <inheritdoc/>
    public async Task<OrderStageChainEditResult> DeleteChainAsync(Guid headerId)
    {
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync();
            var header = await db.OrderStageHeaders.FirstOrDefaultAsync(h => h.Id == headerId);
            if (header is null)
                return new OrderStageChainEditResult(OrderStageChainEditStatus.NotFound, headerId, []);

            var problems = new List<OrderStageChainProblem>();
            if (header.IsProtected)
                problems.Add(new OrderStageChainProblem(OrderStageChainProblemCode.Protected, $"'{header.Name}' is protected and can't be deleted."));
            var shadowNames = await db.OrderStageHeaders.Where(h => h.ShadowOfHeaderId == headerId).Select(h => h.Name).ToListAsync();
            if (shadowNames.Count > 0)
                problems.Add(new OrderStageChainProblem(OrderStageChainProblemCode.BreaksShadow,
                    $"Delete the chains that shadow '{header.Name}' first: {string.Join(", ", shadowNames.Select(n => $"'{n}'"))}."));

            var stages = await db.OrderStages.Where(s => s.HeaderId == headerId).ToListAsync();
            problems.AddRange(await RemovalProblemsAsync(db, stages));
            if (problems.Count > 0)
                return Invalid(headerId, problems.ToArray());

            await using var transaction = await db.Database.BeginTransactionAsync();
            foreach (var stage in stages)
                (stage.PreviousStageId, stage.NextStageId) = (null, null);
            await db.SaveChangesAsync();

            db.OrderStages.RemoveRange(stages);
            db.OrderStageHeaders.Remove(header);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return new OrderStageChainEditResult(OrderStageChainEditStatus.Success, headerId, []);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Deleting stage chain '{HeaderId}' failed.", headerId);
            return new OrderStageChainEditResult(OrderStageChainEditStatus.StorageError, headerId, [],
                "The chain or its orders changed while it was being deleted. Please retry.");
        }
    }

    private static OrderStageChainEditResult Invalid(Guid? headerId, params OrderStageChainProblem[] problems)
        => new(OrderStageChainEditStatus.Invalid, headerId, problems);

    /// <summary>Copies a draft onto a stage, keeping only the fields that apply to the chain's kind.</summary>
    private static OrderStage Apply(OrderStageDraft draft, OrderStage stage, bool isShadow)
    {
        stage.Name = draft.Name.Trim();
        stage.Description = draft.Description.Trim();
        stage.Flags = draft.Flags & ~OrderStageFlagsExtensions.StructuralMask;
        stage.AutoCompleteTime = isShadow ? null : draft.AutoCompleteTime;
        stage.ShadowAnchorStageId = isShadow ? draft.ShadowAnchorStageId : null;
        if (draft.Metadata is not null)
            stage.MetadataJson = draft.Metadata.Count == 0 ? null : JsonSerializer.Serialize(draft.Metadata);
        return stage;
    }

    /// <summary>
    /// Sets the structural flags and links from list order, and returns the links so they can be restored after
    /// the first save clears them.
    /// </summary>
    private static Dictionary<Guid, (Guid? Previous, Guid? Next)> Link(List<OrderStage> stages)
    {
        var links = new Dictionary<Guid, (Guid?, Guid?)>();
        for (var i = 0; i < stages.Count; i++)
        {
            var stage = stages[i];
            stage.PreviousStageId = i > 0 ? stages[i - 1].Id : null;
            stage.NextStageId = i < stages.Count - 1 ? stages[i + 1].Id : null;
            if (i == 0)
                stage.Flags |= OrderStageFlags.IsInitial;
            if (i == stages.Count - 1)
                stage.Flags |= OrderStageFlags.IsTerminal;
            links[stage.Id] = (stage.PreviousStageId, stage.NextStageId);
        }
        return links;
    }

    /// <summary>Why each of these stages can't be deleted: protected, orders on it, or orders queued to enter it.</summary>
    private static async Task<List<OrderStageChainProblem>> RemovalProblemsAsync(OosDbContext db, List<OrderStage> removed)
    {
        var problems = new List<OrderStageChainProblem>();
        if (removed.Count == 0)
            return problems;

        var ids = removed.Select(s => s.Id).ToList();
        var occupied = await db.Orders.Where(o => o.CurrentStageId != null && ids.Contains(o.CurrentStageId.Value))
            .Select(o => o.CurrentStageId!.Value).Distinct().ToListAsync();
        var awaited = await db.OrderQueue.Where(q => ids.Contains(q.EntryStageId))
            .Select(q => q.EntryStageId).Distinct().ToListAsync();

        foreach (var stage in removed)
        {
            if (stage.IsProtected)
                problems.Add(new OrderStageChainProblem(OrderStageChainProblemCode.Protected, $"'{stage.Name}' is protected and can't be removed.", stage.Id));
            if (occupied.Contains(stage.Id))
                problems.Add(new OrderStageChainProblem(OrderStageChainProblemCode.StageInUse, $"'{stage.Name}' has orders on it, so it can't be removed.", stage.Id));
            if (awaited.Contains(stage.Id))
                problems.Add(new OrderStageChainProblem(OrderStageChainProblemCode.StageInUse, $"Queued orders are waiting to enter '{stage.Name}', so it can't be removed.", stage.Id));
        }
        return problems;
    }
}
