using System.ComponentModel.DataAnnotations;
using OpenOrderSystem.Core.Services.EventBus.Actions;
using OpenOrderSystem.Core.Services.EventBus.Actions.Interfaces;

namespace OpenOrderSystem.Core.Data.DataModels.V2.EventBus;

/// <summary>
/// One rule action waiting to run, or already run, written by the dispatcher when an event matches a rule.
/// </summary>
/// <remarks>
/// <para>
/// The dispatcher writes every action an event produces in the same save that marks the
/// <see cref="OutboxEvent"/> processed, so an event's actions are queued exactly once or not at all. The
/// unique index on (<see cref="EventId"/>, <see cref="RuleId"/>, <see cref="ActionIndex"/>) backs that up.
/// </para>
/// <para>
/// The action worker runs each row through the <see cref="IRuleActionHandler"/> registered for
/// <see cref="ActionKey"/>, building a <see cref="RuleActionContext"/> from the row. Execution is at least
/// once, so <see cref="Id"/> is the idempotency key handlers use (<see cref="RuleActionContext.ActionId"/>).
/// </para>
/// <para>
/// Rows run in (<see cref="QueuedAt"/>, <see cref="Sequence"/>) order, never <see cref="Id"/> order. SQL
/// Server does not sort <c>uniqueidentifier</c> in creation order.
/// </para>
/// </remarks>
public class QueuedRuleAction
{
    /// <summary>
    /// The longest action key the database holds.
    /// </summary>
    public const int ActionKeyMaxLength = 100;

    /// <summary>
    /// The longest exception type name <see cref="ErrorType"/> holds. Longer names are cut to fit.
    /// </summary>
    public const int ErrorTypeMaxLength = 256;

    /// <summary>
    /// Unique identifier for the queued action, passed to its handler as
    /// <see cref="RuleActionContext.ActionId"/> and used by handlers as their idempotency key. A version 7
    /// GUID.
    /// </summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>
    /// The <see cref="OutboxEvent.Id"/> of the event that produced this action.
    /// </summary>
    public Guid EventId { get; set; }

    /// <summary>
    /// The key of the event that produced this action, such as <c>order.placed</c>.
    /// </summary>
    [MaxLength(OutboxEvent.EventKeyMaxLength)]
    public string EventKey { get; set; } = string.Empty;

    /// <summary>
    /// The <see cref="EventRule.Id"/> of the rule that queued this action.
    /// </summary>
    /// <remarks>
    /// Not a foreign key: deleting or editing a rule never touches actions it already queued.
    /// </remarks>
    public Guid RuleId { get; set; }

    /// <summary>
    /// The position of this action in its rule's <c>actions</c> list, from zero.
    /// </summary>
    public int ActionIndex { get; set; }

    /// <summary>
    /// The position of this action among every action its event produced, from zero: rules in evaluation
    /// order, then each rule's actions in list order. Orders actions queued at the same
    /// <see cref="QueuedAt"/>.
    /// </summary>
    public int Sequence { get; set; }

    /// <summary>
    /// The action's key, such as <c>print.ticket</c>, naming the <see cref="IRuleActionHandler"/> that runs it.
    /// </summary>
    [MaxLength(ActionKeyMaxLength)]
    public string ActionKey { get; set; } = string.Empty;

    /// <summary>
    /// The <see cref="Devices.DeviceHead.Id"/> of the device a <see cref="RuleActionKind.Device"/> action
    /// targets, resolved from the rule's device key when the event was dispatched. <see langword="null"/>
    /// for <see cref="RuleActionKind.Service"/> actions.
    /// </summary>
    public Guid? TargetDeviceId { get; set; }

    /// <summary>
    /// The handler's input as a JSON object: <c>{ "event": ..., "settings": ... }</c>, which becomes
    /// <see cref="RuleActionContext.Input"/>.
    /// </summary>
    /// <remarks>
    /// The event and the settings are copied in when the action is queued, so the action runs with what the
    /// rule said at the time, even if the rule is edited before it runs.
    /// </remarks>
    public string Input { get; set; } = "{}";

    /// <summary>
    /// Where the action is in its life.
    /// </summary>
    public QueuedRuleActionStatus Status { get; set; } = QueuedRuleActionStatus.Pending;

    /// <summary>
    /// When the dispatcher queued the action.
    /// </summary>
    public DateTimeOffset QueuedAt { get; set; }

    /// <summary>
    /// The earliest time the worker may run the action again after a retryable failure, or
    /// <see langword="null"/> when it may run now.
    /// </summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>
    /// When the action finished, successfully or for good, or <see langword="null"/> while it is pending.
    /// </summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>
    /// How many times the worker has run the action. Zero until the first try.
    /// </summary>
    public int AttemptCount { get; set; }

    /// <summary>
    /// Why the most recent try failed, or <see langword="null"/> if it has not failed.
    /// </summary>
    public string? LastError { get; set; }

    /// <summary>
    /// The full type name of the exception behind the most recent failure, when there was one.
    /// </summary>
    [MaxLength(ErrorTypeMaxLength)]
    public string? ErrorType { get; set; }

    /// <summary>
    /// The device job a successful device action enqueued (<see cref="RuleActionResult.JobId"/>), so an
    /// event can be traced through its action to the job. <see langword="null"/> otherwise.
    /// </summary>
    public Guid? JobId { get; set; }
}

/// <summary>
/// Where a <see cref="QueuedRuleAction"/> is in its life.
/// </summary>
public enum QueuedRuleActionStatus
{
    /// <summary>
    /// Waiting to run, or to run again after a failure that can be retried.
    /// </summary>
    Pending = 0,

    /// <summary>
    /// The handler finished successfully.
    /// </summary>
    Succeeded = 1,

    /// <summary>
    /// The action failed for good (dead-lettered) and will not run again on its own: a permanent failure,
    /// retries used up, or no handler for its key. Setting it back to <see cref="Pending"/> runs it again.
    /// </summary>
    Failed = 2,
}
