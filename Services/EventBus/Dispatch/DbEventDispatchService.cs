using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.EventBus;
using OpenOrderSystem.Core.Rules;
using OpenOrderSystem.Core.Services.EventBus.Actions;
using OpenOrderSystem.Core.Services.EventBus.Actions.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Dispatch.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.EventRules;

namespace OpenOrderSystem.Core.Services.EventBus.Dispatch;

/// <summary>
/// <see cref="IEventDispatchService"/> that reads the outbox and rules from <see cref="OosDbContext"/> and
/// writes <see cref="QueuedRuleAction"/> rows.
/// </summary>
/// <remarks>
/// Rules and devices are read once per run that finds events. Each event is dispatched on a context of its own, so a failed
/// save never leaves another event's changes behind.
/// </remarks>
public sealed class DbEventDispatchService : IEventDispatchService
{
    /// <summary>
    /// How many events are read from the outbox at a time.
    /// </summary>
    internal const int BatchSize = 50;

    private readonly IDbContextFactory<OosDbContext> _contextFactory;
    private readonly IRuleActionCatalog _actions;
    private readonly ILogger<DbEventDispatchService> _logger;
    private readonly TimeProvider _time;

    /// <summary>
    /// Initializes a new instance of <see cref="DbEventDispatchService"/>.
    /// </summary>
    /// <param name="contextFactory">Creates the contexts the dispatcher reads and writes through.</param>
    /// <param name="actions">The rule action catalog rules are parsed against.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="timeProvider">The clock; defaults to <see cref="TimeProvider.System"/>. Tests pass a fake one.</param>
    public DbEventDispatchService(
        IDbContextFactory<OosDbContext> contextFactory,
        IRuleActionCatalog actions,
        ILogger<DbEventDispatchService> logger,
        TimeProvider? timeProvider = null)
    {
        _contextFactory = contextFactory;
        _actions = actions;
        _logger = logger;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<EventDispatchResult> DispatchPendingAsync(CancellationToken ct = default)
    {
        // Read when the first batch has events, so an idle run (most fallback runs) is one query.
        RuleSet? rules = null;
        var tried = new HashSet<Guid>();
        int dispatched = 0, failed = 0, queued = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            List<Guid> batch;
            await using (var db = await _contextFactory.CreateDbContextAsync(ct))
            {
                // Events that failed earlier in this run are left out, so they are retried on the next run
                // instead of over and over in this one.
                batch = await db.OutboxEvents.AsNoTracking()
                    .Where(e => e.ProcessedAt == null && e.AttemptCount < IEventDispatchService.MaxAttempts
                        && !tried.Contains(e.Id))
                    .OrderBy(e => e.OccurredAt)
                    .Select(e => e.Id)
                    .Take(BatchSize)
                    .ToListAsync(ct);
            }

            if (batch.Count == 0)
                return new EventDispatchResult(dispatched, failed, queued);

            rules ??= await LoadRulesAsync(ct);

            foreach (var id in batch)
            {
                ct.ThrowIfCancellationRequested();
                tried.Add(id);

                switch (await DispatchOneAsync(id, rules, ct))
                {
                    case { } count:
                        dispatched++;
                        queued += count;
                        break;
                    default:
                        failed++;
                        break;
                }
            }
        }
    }

    /// <summary>
    /// Dispatches one event on a context of its own.
    /// </summary>
    /// <returns>
    /// How many actions were queued, or <see langword="null"/> when the event failed and was left for a
    /// later run. An event already processed by the time it is read counts as dispatched with none.
    /// </returns>
    private async Task<int?> DispatchOneAsync(Guid id, RuleSet rules, CancellationToken ct)
    {
        try
        {
            await using var db = await _contextFactory.CreateDbContextAsync(ct);

            var evt = await db.OutboxEvents.FirstOrDefaultAsync(e => e.Id == id && e.ProcessedAt == null, ct);
            if (evt is null)
                return 0;

            var actions = Evaluate(evt, rules);
            var now = _time.GetUtcNow();

            for (var i = 0; i < actions.Count; i++)
            {
                actions[i].Sequence = i;
                actions[i].QueuedAt = now;
            }

            db.QueuedRuleActions.AddRange(actions);
            evt.AttemptCount++;
            evt.LastError = null;
            evt.ProcessedAt = now;

            await db.SaveChangesAsync(ct);

            _logger.LogDebug("Dispatched event {EventId} ({EventKey}): {Count} action(s) queued.",
                evt.Id, evt.EventKey, actions.Count);
            return actions.Count;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await RecordFailureAsync(id, ex, ct);
            return null;
        }
    }

    /// <summary>
    /// Evaluates the rules for an event and builds the actions to queue, without saving anything.
    /// </summary>
    /// <exception cref="EventDispatchException">The event's payload is not a JSON object.</exception>
    private List<QueuedRuleAction> Evaluate(OutboxEvent evt, RuleSet rules)
    {
        JsonDocument payload;
        try
        {
            payload = JsonDocument.Parse(evt.Payload);
        }
        catch (JsonException ex)
        {
            throw new EventDispatchException($"The event's payload is not valid JSON: {ex.Message}");
        }

        using (payload)
        {
            var root = payload.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new EventDispatchException(
                    $"The event's payload must be a JSON object, but was {RuleJson.Describe(root.ValueKind)}.");

            var queued = new List<QueuedRuleAction>();
            int? stopAfterPriority = null;

            foreach (var rule in rules.For(evt.EventKey))
            {
                if (stopAfterPriority is { } priority && rule.Priority != priority)
                    break;

                if (!ConditionEvaluator.Evaluate(rule.Trigger, root))
                    continue;

                foreach (var action in rule.Actions)
                    queued.Add(CreateAction(evt, rule, action, root));

                var mode = rule.Flags.FlowMode();
                if (mode == EventRuleFlags.StopAfterRule)
                    break;
                if (mode == EventRuleFlags.StopAfterPriority)
                    stopAfterPriority ??= rule.Priority;
            }

            return queued;
        }
    }

    private static QueuedRuleAction CreateAction(OutboxEvent evt, PreparedRule rule, PreparedAction action,
        JsonElement payload) => new()
    {
        EventId = evt.Id,
        EventKey = evt.EventKey,
        RuleId = rule.Id,
        ActionIndex = action.Index,
        ActionKey = action.Key,
        TargetDeviceId = action.TargetDeviceId,
        Input = WriteInput(payload, action.Settings),
    };

    /// <summary>
    /// Writes a handler's input: <c>{ "event": ..., "settings": ... }</c>.
    /// </summary>
    private static string WriteInput(JsonElement payload, JsonElement settings)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WritePropertyName(RuleActionSettings.EventKey);
            payload.WriteTo(writer);
            writer.WritePropertyName(RuleActionSettings.SettingsKey);
            settings.WriteTo(writer);
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Raises the event's attempt count and records why it failed, on a fresh context.
    /// </summary>
    private async Task RecordFailureAsync(Guid id, Exception error, CancellationToken ct)
    {
        var reason = error is EventDispatchException ? error.Message : $"{error.GetType().Name}: {error.Message}";

        try
        {
            await using var db = await _contextFactory.CreateDbContextAsync(ct);
            var evt = await db.OutboxEvents.FirstOrDefaultAsync(e => e.Id == id, ct);
            if (evt is null)
                return;

            evt.AttemptCount++;
            evt.LastError = reason;
            await db.SaveChangesAsync(ct);

            if (evt.AttemptCount >= IEventDispatchService.MaxAttempts)
                _logger.LogError(error,
                    "Event {EventId} ({EventKey}) failed to dispatch {Attempts} times and will not be tried again until its attempt count is reset. {Reason}",
                    id, evt.EventKey, evt.AttemptCount, reason);
            else
                _logger.LogWarning(error,
                    "Event {EventId} ({EventKey}) failed to dispatch on attempt {Attempt} of {MaxAttempts} and will be retried. {Reason}",
                    id, evt.EventKey, evt.AttemptCount, IEventDispatchService.MaxAttempts, reason);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception recordError)
        {
            // The attempt goes uncounted, so the event is retried on the next run as if this one never happened.
            _logger.LogError(recordError,
                "Event {EventId} failed to dispatch, and recording the failure also failed. Dispatch failure: {Reason}",
                id, reason);
        }
    }

    // ------------------------------------------------------------------ rules

    /// <summary>
    /// Reads every enabled rule and every device, ready to be prepared per event key as events need them.
    /// </summary>
    private async Task<RuleSet> LoadRulesAsync(CancellationToken ct)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);

        var rules = await db.EventRules.AsNoTracking().ToListAsync(ct);
        var devices = await db.Devices.AsNoTracking()
            .Select(d => new DeviceRef(d.Id, d.Key, d.DeviceType))
            .ToListAsync(ct);

        return new RuleSet(this, rules.Where(r => (r.Flags & EventRuleFlags.Disabled) == 0).ToList(),
            devices.ToDictionary(d => d.Key, StringComparer.Ordinal));
    }

    /// <summary>
    /// Parses a rule and resolves its device targets, or returns <see langword="null"/> and logs why the rule
    /// is skipped.
    /// </summary>
    private PreparedRule? Prepare(EventRule rule, IReadOnlyDictionary<string, DeviceRef> devices)
    {
        if (!rule.Flags.HasValidFlowMode())
        {
            _logger.LogWarning(
                "Skipping event rule {RuleId} for {EventKey}: its flow mode {FlowMode} is not valid.",
                rule.Id, rule.EventKey, (int)rule.Flags.FlowMode());
            return null;
        }

        var errors = new RuleErrorList();
        var parsed = EventRuleParser.TryParse(_actions, rule, errors);

        if (errors.Count > 0 || parsed.Trigger is null)
        {
            _logger.LogWarning(
                "Skipping event rule {RuleId} for {EventKey}: it no longer parses. {Errors}",
                rule.Id, rule.EventKey, string.Join("; ", errors.Select(e => e.ToString())));
            return null;
        }

        var actions = new List<PreparedAction>(parsed.Actions.Count);
        foreach (var action in parsed.Actions)
        {
            Guid? targetId = null;

            if (action.Action.Kind == RuleActionKind.Device)
            {
                if (action.Target is not { } key || !devices.TryGetValue(key, out var device))
                {
                    _logger.LogWarning(
                        "Skipping event rule {RuleId} for {EventKey}: action {Index} ({ActionKey}) targets device \"{Target}\", which does not exist.",
                        rule.Id, rule.EventKey, action.Index, action.Action.Key, action.Target);
                    return null;
                }

                if (!string.Equals(device.DeviceType, action.Action.TargetDeviceTypeKey, StringComparison.Ordinal))
                {
                    _logger.LogWarning(
                        "Skipping event rule {RuleId} for {EventKey}: action {Index} ({ActionKey}) targets device \"{Target}\", which is a \"{DeviceType}\" device, not \"{Expected}\".",
                        rule.Id, rule.EventKey, action.Index, action.Action.Key, key, device.DeviceType,
                        action.Action.TargetDeviceTypeKey);
                    return null;
                }

                targetId = device.Id;
            }

            actions.Add(new PreparedAction(action.Index, action.Action.Key, targetId, action.Settings));
        }

        return new PreparedRule(rule.Id, rule.Priority, rule.Flags, parsed.Trigger, actions);
    }

    /// <summary>
    /// The enabled rules of one run, prepared for each event key the first time an event with that key is
    /// dispatched, so a broken rule is logged once per run and only when it would have been used.
    /// </summary>
    private sealed class RuleSet(
        DbEventDispatchService owner,
        List<EventRule> rules,
        IReadOnlyDictionary<string, DeviceRef> devices)
    {
        private readonly Dictionary<string, IReadOnlyList<PreparedRule>> _byKey = new(StringComparer.Ordinal);

        /// <summary>
        /// The usable rules for an event key, highest priority first, ties oldest first.
        /// </summary>
        public IReadOnlyList<PreparedRule> For(string eventKey)
        {
            if (_byKey.TryGetValue(eventKey, out var prepared))
                return prepared;

            // Ties are broken in memory with Guid.CompareTo, which orders version 7 GUIDs by creation time.
            // ORDER BY Id would not: SQL Server sorts uniqueidentifier differently.
            prepared = rules
                .Where(r => string.Equals(r.EventKey, eventKey, StringComparison.Ordinal))
                .OrderByDescending(r => r.Priority)
                .ThenBy(r => r.Id)
                .Select(r => owner.Prepare(r, devices))
                .OfType<PreparedRule>()
                .ToList();

            _byKey[eventKey] = prepared;
            return prepared;
        }
    }

    private sealed record DeviceRef(Guid Id, string Key, string DeviceType);

    private sealed record PreparedRule(
        Guid Id,
        int Priority,
        EventRuleFlags Flags,
        ConditionNode Trigger,
        IReadOnlyList<PreparedAction> Actions);

    private sealed record PreparedAction(int Index, string Key, Guid? TargetDeviceId, JsonElement Settings);

    /// <summary>
    /// A problem with an event itself that stops it being dispatched. Its message is stored as
    /// <see cref="OutboxEvent.LastError"/> as is.
    /// </summary>
    private sealed class EventDispatchException(string message) : Exception(message);
}
