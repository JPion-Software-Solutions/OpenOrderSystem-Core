using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.EventBus;
using OpenOrderSystem.Core.Services.EventBus.Retention.Interfaces;

namespace OpenOrderSystem.Core.Services.EventBus.Retention;

/// <summary>
/// <see cref="IEventBusRetentionService"/> that deletes from <see cref="OosDbContext"/> in batches of
/// <see cref="BatchSize"/>, so a large first prune never holds a long lock, which matters most on SQLite.
/// </summary>
public sealed class DbEventBusRetentionService : IEventBusRetentionService
{
    /// <summary>
    /// How many rows are deleted per statement.
    /// </summary>
    internal const int BatchSize = 500;

    private readonly IDbContextFactory<OosDbContext> _contextFactory;
    private readonly TimeProvider _time;

    /// <summary>
    /// Initializes a new instance of <see cref="DbEventBusRetentionService"/>.
    /// </summary>
    /// <param name="contextFactory">Creates the context the deletes run on.</param>
    /// <param name="timeProvider">The clock; defaults to <see cref="TimeProvider.System"/>. Tests pass a fake one.</param>
    public DbEventBusRetentionService(IDbContextFactory<OosDbContext> contextFactory, TimeProvider? timeProvider = null)
    {
        _contextFactory = contextFactory;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<EventBusPruneResult> PruneAsync(EventBusRetention retention, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(retention);

        var now = _time.GetUtcNow();
        await using var db = await _contextFactory.CreateDbContextAsync(ct);

        var events = 0;
        var succeeded = 0;
        var deadLettered = 0;

        if (retention.Finished is { } finished)
        {
            var cutoff = now - finished;
            events = await DeleteInBatchesAsync(db.OutboxEvents, e => e.Id,
                e => e.ProcessedAt != null && e.ProcessedAt < cutoff, ct);
            succeeded = await DeleteInBatchesAsync(db.QueuedRuleActions, a => a.Id,
                a => a.Status == QueuedRuleActionStatus.Succeeded && a.CompletedAt != null && a.CompletedAt < cutoff, ct);
        }

        if (retention.DeadLetter is { } deadLetter)
        {
            var cutoff = now - deadLetter;
            deadLettered = await DeleteInBatchesAsync(db.QueuedRuleActions, a => a.Id,
                a => a.Status == QueuedRuleActionStatus.Failed && a.CompletedAt != null && a.CompletedAt < cutoff, ct);
        }

        return new EventBusPruneResult(events, succeeded, deadLettered);
    }

    /// <summary>
    /// Deletes the rows matching <paramref name="expired"/>, <see cref="BatchSize"/> at a time, each batch in its
    /// own statement.
    /// </summary>
    private static async Task<int> DeleteInBatchesAsync<TEntity>(
        DbSet<TEntity> set,
        Expression<Func<TEntity, Guid>> key,
        Expression<Func<TEntity, bool>> expired,
        CancellationToken ct) where TEntity : class
    {
        var total = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            var ids = await set.AsNoTracking().Where(expired).Select(key).Take(BatchSize).ToListAsync(ct);
            if (ids.Count == 0)
                return total;

            total += await set.Where(expired).Where(ContainsKey(key, ids)).ExecuteDeleteAsync(ct);

            if (ids.Count < BatchSize)
                return total;
        }
    }

    /// <summary>
    /// Builds <c>e =&gt; ids.Contains(key(e))</c> as an expression EF can translate.
    /// </summary>
    private static Expression<Func<TEntity, bool>> ContainsKey<TEntity>(Expression<Func<TEntity, Guid>> key, List<Guid> ids)
    {
        var contains = Expression.Call(
            typeof(Enumerable), nameof(Enumerable.Contains), [typeof(Guid)],
            Expression.Constant(ids), key.Body);
        return Expression.Lambda<Func<TEntity, bool>>(contains, key.Parameters);
    }
}
