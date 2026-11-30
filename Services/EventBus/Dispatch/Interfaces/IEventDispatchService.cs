using OpenOrderSystem.Core.Data.DataModels.V2.EventBus;
using OpenOrderSystem.Core.Services.EventBus.Jobs;

namespace OpenOrderSystem.Core.Services.EventBus.Dispatch.Interfaces;

/// <summary>
/// Turns events waiting in the outbox into queued rule actions.
/// </summary>
/// <remarks>
/// <para>
/// Called by <c>EventDispatchJob</c>, which runs on a fallback timer and whenever
/// <see cref="IEventDispatchSignalService.RequestDispatch"/> wakes it. Nothing else needs to call it.
/// </para>
/// <para>
/// Not safe to run twice at once against the same database. The job never overlaps itself, and OOS runs one
/// instance per store.
/// </para>
/// </remarks>
public interface IEventDispatchService
{
    /// <summary>
    /// How many times an event is tried before the dispatcher stops picking it up.
    /// </summary>
    /// <remarks>
    /// An event that reaches this many tries stays in the outbox, unprocessed, with its
    /// <see cref="OutboxEvent.LastError"/>. Setting its <see cref="OutboxEvent.AttemptCount"/> back below
    /// this makes the dispatcher try it again.
    /// </remarks>
    const int MaxAttempts = 5;

    /// <summary>
    /// Dispatches every event waiting in the outbox, oldest first, until none are left.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For each unprocessed event with fewer than <see cref="MaxAttempts"/> tries, in
    /// <see cref="OutboxEvent.OccurredAt"/> order, the enabled rules for its key are evaluated in priority
    /// order, honoring each matched rule's flow mode. Every action of every matched rule is written as a
    /// <see cref="QueuedRuleAction"/> in the same save that sets the event's
    /// <see cref="OutboxEvent.ProcessedAt"/>, so an event's actions are queued once or not at all.
    /// </para>
    /// <para>
    /// A rule that can no longer be used is skipped with a warning, and the event's other rules still run:
    /// its body no longer parses (for example, an action it names was removed), its flow mode is not
    /// valid, or a device it targets was deleted or changed type. Retrying cannot fix those.
    /// </para>
    /// <para>
    /// An event that fails to dispatch, for example because its payload is not a JSON object or the save
    /// fails, has its <see cref="OutboxEvent.AttemptCount"/> raised and <see cref="OutboxEvent.LastError"/>
    /// set, and is retried on a later run. One failing event never holds up the others.
    /// </para>
    /// </remarks>
    /// <param name="ct">Stops dispatching. Events already dispatched stay dispatched.</param>
    /// <returns>What the run did.</returns>
    Task<EventDispatchResult> DispatchPendingAsync(CancellationToken ct = default);
}

/// <summary>
/// What one <see cref="IEventDispatchService.DispatchPendingAsync"/> run did.
/// </summary>
/// <param name="Dispatched">Events marked processed, including those that matched no rule.</param>
/// <param name="Failed">Events that failed and were left for a later run.</param>
/// <param name="ActionsQueued">Rule actions written to the queue.</param>
public sealed record EventDispatchResult(int Dispatched, int Failed, int ActionsQueued)
{
    /// <summary>
    /// <see langword="true"/> when the run found no events to dispatch.
    /// </summary>
    public bool Idle => Dispatched == 0 && Failed == 0;
}
