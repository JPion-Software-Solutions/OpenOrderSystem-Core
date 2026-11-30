using OpenOrderSystem.Core.Data.DataModels.V2.EventBus;
using OpenOrderSystem.Core.Services.EventBus.Actions;
using OpenOrderSystem.Core.Services.EventBus.Actions.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Jobs;

namespace OpenOrderSystem.Core.Services.EventBus.Worker.Interfaces;

/// <summary>
/// Runs queued rule actions through their <see cref="IRuleActionHandler"/>s.
/// </summary>
/// <remarks>
/// <para>
/// Called by <c>RuleActionWorkerJob</c>, which runs on a fallback timer and whenever
/// <see cref="IRuleActionWorkerSignalService.RequestRun"/> wakes it. Nothing else needs to call it.
/// </para>
/// <para>
/// Not safe to run twice at once against the same database: rows are not claimed, so two runs could run the
/// same action at the same time. The job never overlaps itself, and OOS runs one instance per store.
/// Handlers are idempotent on <see cref="RuleActionContext.ActionId"/> anyway, because execution is at
/// least once.
/// </para>
/// </remarks>
public interface IRuleActionWorkerService
{
    /// <summary>
    /// How many times an action is run before a retryable failure dead-letters it.
    /// </summary>
    const int MaxAttempts = 5;

    /// <summary>
    /// How many actions run at once.
    /// </summary>
    const int MaxConcurrency = 4;

    /// <summary>
    /// How long the worker waits before running an action again after a retryable failure.
    /// </summary>
    static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Runs every pending action that is due, oldest first, until none are left.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Takes <see cref="QueuedRuleActionStatus.Pending"/> actions whose
    /// <see cref="QueuedRuleAction.NextAttemptAt"/> has passed or is not set, in
    /// (<see cref="QueuedRuleAction.QueuedAt"/>, <see cref="QueuedRuleAction.Sequence"/>) order, and runs up
    /// to <see cref="MaxConcurrency"/> at once, each in a DI scope of its own and cut off after its action's
    /// <see cref="RuleActionDescriptor.Timeout"/>. Each action is run at most once per call.
    /// </para>
    /// <para>
    /// What the result does to the row:
    /// </para>
    /// <list type="bullet">
    /// <item><see cref="RuleActionStatus.Success"/>: <see cref="QueuedRuleActionStatus.Succeeded"/>, with its <see cref="QueuedRuleAction.JobId"/>.</item>
    /// <item>
    /// <see cref="RuleActionStatus.RetryableFailure"/> (including an exception) and
    /// <see cref="RuleActionStatus.Timeout"/>: run again after <see cref="RetryDelay"/>, or
    /// <see cref="QueuedRuleActionStatus.Failed"/> once it has been run <see cref="MaxAttempts"/> times.
    /// </item>
    /// <item><see cref="RuleActionStatus.PermanentFailure"/>: <see cref="QueuedRuleActionStatus.Failed"/> at once.</item>
    /// <item><see cref="RuleActionStatus.Cancelled"/>: left as it was; the attempt is not counted.</item>
    /// </list>
    /// <para>
    /// An action with no handler registered for its key, or whose input is not a JSON object, is
    /// <see cref="QueuedRuleActionStatus.Failed"/> without running.
    /// </para>
    /// </remarks>
    /// <param name="ct">Stops the run. Actions in flight see it as cancellation and are not counted.</param>
    /// <returns>What the run did.</returns>
    Task<RuleActionRunResult> RunPendingAsync(CancellationToken ct = default);
}

/// <summary>
/// What one <see cref="IRuleActionWorkerService.RunPendingAsync"/> run did.
/// </summary>
/// <param name="Succeeded">Actions that completed.</param>
/// <param name="Retrying">Actions that failed and will be run again.</param>
/// <param name="Failed">Actions that failed for good (dead-lettered).</param>
/// <param name="Cancelled">Actions whose run was cancelled and not counted.</param>
public sealed record RuleActionRunResult(int Succeeded, int Retrying, int Failed, int Cancelled)
{
    /// <summary>
    /// <see langword="true"/> when the run found no actions to run.
    /// </summary>
    public bool Idle => Succeeded == 0 && Retrying == 0 && Failed == 0 && Cancelled == 0;
}
