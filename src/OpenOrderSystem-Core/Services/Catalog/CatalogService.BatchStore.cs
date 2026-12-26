using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;
using OpenOrderSystem.Core.Services.Catalog.Dto;

namespace OpenOrderSystem.Core.Services.Catalog;

public partial class CatalogService
{
    public async Task<CatalogBatchResult> ScheduleBatch(CatalogBatchScheduleDto schedule)
    {
        var now = DateTimeOffset.UtcNow;
        var name = schedule.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > StoredCatalogBatch.MaxNameLength)
            return FailBatch(CatalogResultStatus.ValidationError, $"The name is required, and can't be longer than {StoredCatalogBatch.MaxNameLength} characters.");
        if (string.IsNullOrWhiteSpace(schedule.CreatedById))
            return FailBatch(CatalogResultStatus.ValidationError, "The user scheduling the batch is required.");
        if (schedule.End is { } end && (end <= schedule.Start || end <= now))
            return FailBatch(CatalogResultStatus.ValidationError, "The end must be in the future and after the start.");

        // Something else may change what an update or remove depends on before it starts, such as another batch ending.
        // Adds are different: what's wrong with one now is worth fixing now.
        var check = await CheckBatch(schedule.Batch);
        if (!check.IsSuccess && (check.Status != CatalogResultStatus.Conflict || check.Problems.Any(IsAdd)))
            return check;
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            await using var transaction = await ctx.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var stored = new StoredCatalogBatch
            {
                Name        = name,
                Status      = CatalogBatchStatus.Scheduled,
                StartUtc    = schedule.Start.ToUniversalTime(),
                EndUtc      = schedule.End?.ToUniversalTime(),
                BatchJson   = CatalogBatchJson.Write(schedule.Batch),
                CreatedById = schedule.CreatedById,
                CreatedUtc  = now
            };

            if (stored.EndUtc is not null && PricedVariants(schedule.Batch) is { Count: > 0 } priced)
            {
                var others = await ctx.CatalogBatches.AsNoTracking()
                    .Where(b => (b.Status == CatalogBatchStatus.Scheduled || b.Status == CatalogBatchStatus.Applied)
                                && b.EndUtc != null && b.EndUtc > stored.StartUtc && b.StartUtc < stored.EndUtc)
                    .ToListAsync();
                if (others.FirstOrDefault(o => ReadStored(o.BatchJson) is { } other && PricedVariants(other).Overlaps(priced)) is { } overlap)
                    return FailBatch(CatalogResultStatus.Conflict, $"'{overlap.Name}' already changes one of these prices during that time.");
            }

            ctx.CatalogBatches.Add(stored);
            await ctx.SaveChangesAsync();
            await transaction.CommitAsync();
            return new CatalogBatchResult { StoredId = stored.Id, Warnings = check.Problems };
        }
        catch (Exception ex) { return FailBatch(CatalogResultStatus.StorageError, ex.Message); }

        static bool IsAdd(CatalogBatchProblem problem) => problem.Path.StartsWith("add[", StringComparison.Ordinal);

        static HashSet<Guid> PricedVariants(CatalogBatch batch) => (batch.Update ?? [])
            .Where(e => e is { Type: CatalogBatchEntryType.Variant, Id: not null } && e.Values is { } values
                        && (values.ContainsKey("Price") || values.ContainsKey("StrikePrice")))
            .Select(e => e.Id!.Value).ToHashSet();
    }

    public async Task<IReadOnlyList<StoredCatalogBatchDto>> GetStoredBatches(params CatalogBatchStatus[] statuses)
    {
        await using var ctx = await _contextFactory.CreateDbContextAsync();
        var query = ctx.CatalogBatches.AsNoTracking();
        if (statuses.Length > 0)
        {
            var wanted = statuses.ToList();
            query = query.Where(b => wanted.Contains(b.Status));
        }
        var rows = await query.OrderBy(b => b.StartUtc)
            .Select(b => new { b.Id, b.Name, b.Status, b.StartUtc, b.EndUtc, b.CreatedById, b.CreatedUtc, b.AppliedUtc, b.EndedUtc, b.ProblemsJson })
            .ToListAsync();
        return rows.Select(b => new StoredCatalogBatchDto(b.Id, b.Name, b.Status, b.StartUtc, b.EndUtc, b.CreatedById, b.CreatedUtc, b.AppliedUtc, b.EndedUtc,
            b.ProblemsJson is null ? [] : JsonSerializer.Deserialize<List<CatalogBatchProblem>>(b.ProblemsJson)!)).ToList();
    }

    public async Task<CatalogBatch?> GetStoredBatchContent(Guid id)
    {
        await using var ctx = await _contextFactory.CreateDbContextAsync();
        var json = await ctx.CatalogBatches.Where(b => b.Id == id).Select(b => b.BatchJson).FirstOrDefaultAsync();
        return json is null ? null : ReadStored(json);
    }

    public async Task<IReadOnlyList<DueCatalogBatch>> GetDueBatches()
    {
        var now = DateTimeOffset.UtcNow;
        await using var ctx = await _contextFactory.CreateDbContextAsync();
        var due = await ctx.CatalogBatches
            .Where(b => b.Status == CatalogBatchStatus.Scheduled && b.StartUtc <= now || b.Status == CatalogBatchStatus.Applied && b.EndUtc <= now)
            .Select(b => new { b.Id, b.Name, b.Status, b.StartUtc, b.EndUtc, b.CreatedUtc })
            .ToListAsync();
        return due.OrderBy(b => b.Status == CatalogBatchStatus.Applied ? b.EndUtc : b.StartUtc)
            .ThenBy(b => b.Status == CatalogBatchStatus.Applied ? 0 : 1)
            .ThenBy(b => b.CreatedUtc)
            .Select(b => b.Status == CatalogBatchStatus.Applied
                ? new DueCatalogBatch(b.Id, b.Name, b.EndUtc!.Value, true, b.EndUtc)
                : new DueCatalogBatch(b.Id, b.Name, b.StartUtc, false, b.EndUtc))
            .ToList();
    }

    public async Task<CatalogBatchResult> ApplyStoredBatch(Guid id)
    {
        try
        {
            // Applying one that's already over would only change prices to change them back.
            var now = DateTimeOffset.UtcNow;
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            if (await ctx.CatalogBatches.Where(b => b.Id == id && b.Status == CatalogBatchStatus.Scheduled && b.EndUtc <= now)
                    .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, CatalogBatchStatus.Missed)) > 0)
                return FailBatch(CatalogResultStatus.Conflict, "Its end has already passed.");
        }
        catch (Exception ex) { return FailBatch(CatalogResultStatus.StorageError, ex.Message); }

        var result = await RunStoredAsync(id, CatalogBatchStatus.Scheduled, undoing: false);
        // Without problems it wasn't the batch that was refused: it wasn't scheduled, or the database failed.
        if (result.Problems.Count == 0) return result;
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var problems = JsonSerializer.Serialize(result.Problems);
            await ctx.CatalogBatches.Where(b => b.Id == id && b.Status == CatalogBatchStatus.Scheduled)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, CatalogBatchStatus.Failed).SetProperty(b => b.ProblemsJson, problems));
            return result;
        }
        catch (Exception ex) { return FailBatch(CatalogResultStatus.StorageError, ex.Message); }
    }

    public Task<CatalogBatchResult> EndStoredBatch(Guid id) => RunStoredAsync(id, CatalogBatchStatus.Applied, undoing: true);

    public async Task<CatalogBatchResult> CancelStoredBatch(Guid id)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            if (await ctx.CatalogBatches.Where(b => b.Id == id && b.Status == CatalogBatchStatus.Scheduled)
                    .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, CatalogBatchStatus.Canceled)) > 0)
                return new CatalogBatchResult { StoredId = id };
        }
        catch (Exception ex) { return FailBatch(CatalogResultStatus.StorageError, ex.Message); }
        return await EndStoredBatch(id);
    }

    /// <summary>Applies or undoes a stored batch, and updates its row in the same transaction.</summary>
    /// <param name="expected">The status it has to have, so it can't run twice.</param>
    private async Task<CatalogBatchResult> RunStoredAsync(Guid id, CatalogBatchStatus expected, bool undoing)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            await using var transaction = await ctx.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var stored = await ctx.CatalogBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id);
            if (stored is null) return new CatalogBatchResult { Status = CatalogResultStatus.NotFound };
            if (stored.Status != expected)
                return FailBatch(CatalogResultStatus.Conflict, $"'{stored.Name}' is {stored.Status.ToString().ToLowerInvariant()}, not {expected.ToString().ToLowerInvariant()}.");

            if (!CatalogBatchJson.TryRead((undoing ? stored.UndoJson : stored.BatchJson) ?? string.Empty, out var batch, out var unreadable))
                return new CatalogBatchResult { Status = CatalogResultStatus.ValidationError, Message = "The stored batch can't be read.", Problems = [unreadable] };

            var result = await RunBatchAsync(ctx, batch, undoing);
            if (!result.IsSuccess) return result;

            var now = DateTimeOffset.UtcNow;
            if (undoing)
            {
                stored.Status       = CatalogBatchStatus.Ended;
                stored.EndedUtc     = now;
                stored.ProblemsJson = result.Skipped.Count == 0 ? null : JsonSerializer.Serialize(result.Skipped);
            }
            else
            {
                stored.Status     = CatalogBatchStatus.Applied;
                stored.AppliedUtc = now;
                stored.UndoJson   = CatalogBatchJson.Write(result.Undo!);
            }
            ctx.CatalogBatches.Update(stored);
            await ctx.SaveChangesAsync();
            await transaction.CommitAsync();
            return new CatalogBatchResult { StoredId = id, Skipped = result.Skipped, Undo = result.Undo, AddedIds = result.AddedIds };
        }
        catch (Exception ex) { return FailBatch(CatalogResultStatus.StorageError, ex.Message); }
    }

    private static CatalogBatch? ReadStored(string json) => CatalogBatchJson.TryRead(json, out var batch, out _) ? batch : null;

    private static CatalogBatchResult FailBatch(CatalogResultStatus status, string message) => new() { Status = status, Message = message };
}
