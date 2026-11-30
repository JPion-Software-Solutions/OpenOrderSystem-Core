using OpenOrderSystem.Core.Data.DataModels.V2.EventBus;
using OpenOrderSystem.Core.Services.EventBus.Jobs;

namespace OpenOrderSystem.Core.Services.EventBus.Retention.Interfaces;

/// <summary>
/// Deletes finished event bus records once they are older than their retention period.
/// </summary>
/// <remarks>
/// <para>
/// Called by <c>EventBusRetentionJob</c> at the end of each business day. Only finished records are ever
/// deleted:
/// </para>
/// <list type="bullet">
/// <item>Processed <see cref="OutboxEvent"/>s, by <see cref="OutboxEvent.ProcessedAt"/>.</item>
/// <item><see cref="QueuedRuleActionStatus.Succeeded"/> actions, by <see cref="QueuedRuleAction.CompletedAt"/>.</item>
/// <item>
/// <see cref="QueuedRuleActionStatus.Failed"/> (dead-lettered) actions, by
/// <see cref="QueuedRuleAction.CompletedAt"/>, on their own, usually longer, period.
/// </item>
/// </list>
/// <para>
/// Unprocessed events, including ones parked after too many failed tries, and
/// <see cref="QueuedRuleActionStatus.Pending"/> actions are never deleted: they are work still to do, or problems
/// someone needs to see. An action outlives its event without harm, because its input is a copy.
/// </para>
/// </remarks>
public interface IEventBusRetentionService
{
    /// <summary>
    /// Deletes every finished record older than its retention period, in small batches.
    /// </summary>
    /// <param name="retention">How long to keep each kind of record.</param>
    /// <param name="ct">Stops the prune between batches. Batches already deleted stay deleted.</param>
    /// <returns>How many of each were deleted.</returns>
    Task<EventBusPruneResult> PruneAsync(EventBusRetention retention, CancellationToken ct = default);
}

/// <summary>
/// How long the retention job keeps finished event bus records.
/// </summary>
/// <param name="Finished">
/// How long to keep processed events and succeeded actions. <see langword="null"/> keeps them forever.
/// </param>
/// <param name="DeadLetter">
/// How long to keep dead-lettered actions. <see langword="null"/> keeps them forever.
/// </param>
public sealed record EventBusRetention(TimeSpan? Finished, TimeSpan? DeadLetter)
{
    /// <summary>
    /// Builds the retention from day counts as stored in the configuration, where zero or less means keep forever.
    /// </summary>
    public static EventBusRetention FromDays(int finishedDays, int deadLetterDays) =>
        new(Days(finishedDays), Days(deadLetterDays));

    private static TimeSpan? Days(int days) => days > 0 ? TimeSpan.FromDays(days) : null;
}

/// <summary>
/// What one <see cref="IEventBusRetentionService.PruneAsync"/> deleted.
/// </summary>
/// <param name="Events">Processed outbox events.</param>
/// <param name="SucceededActions">Succeeded rule actions.</param>
/// <param name="DeadLetteredActions">Dead-lettered rule actions.</param>
public sealed record EventBusPruneResult(int Events, int SucceededActions, int DeadLetteredActions)
{
    /// <summary>The total number of records deleted.</summary>
    public int Total => Events + SucceededActions + DeadLetteredActions;
}
