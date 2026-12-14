# Dispatching

The dispatcher turns events waiting in the outbox into queued rule actions. Source:
`Services/EventBus/Dispatch/DbEventDispatchService.cs` (`IEventDispatchService`) and `Services/EventBus/Jobs/EventDispatchJob.cs`.

## When it runs

`EventDispatchJob` is a Quartz **system** job (group `system`, like the post-boot task runner), added by the boot mode.
It never runs twice at once.

| Trigger | When |
|---|---|
| **Wake** | After every successful save that raised an event. `ISystemEventBus` arms a one-shot hook on the context's `SavedChanges`, which calls `IEventDispatchSignalService.RequestDispatch` |
| **Fallback** | Every 15 seconds (`EventDispatchJob.FallbackInterval`). Picks up anything a wake missed |

- **You never wake it yourself.** Raise the event and save; the bus does the rest.
- **Wakes are combined.** While one wake is waiting for the job to start, more requests do nothing, so a burst of
  orders wakes the dispatcher once. The job clears the flag as it starts, before it reads the outbox, so nothing
  saved after that is missed.
- **Explicit transactions wake early.** Inside `BeginTransaction` the wake fires at `SaveChanges`, before the
  commit. The dispatcher finds nothing yet, and the fallback picks the event up. Nothing in OOS does this today.

## What one run does

1. Reads unprocessed events (`ProcessedAt` is null, fewer than 5 attempts) in `OccurredAt` order, 50 at a time,
   until none are left.
2. For each event, on its own context:
   - evaluates the enabled rules for its key, highest `Priority` first, ties oldest `Id` first (compared in memory)
   - runs each rule's trigger against the event payload with the shared condition engine
   - for a matched rule, queues every action in list order, then applies the rule's flow mode:
     `StopAfterRule` stops now, `StopAfterPriority` finishes that priority, then stops
   - writes the actions and sets `ProcessedAt` (UTC) and `AttemptCount` in **one save**
3. Rules and devices are read once per run, and only when there are events.
4. If the run queued any actions, the job wakes the action worker. See [Running actions](Running-Actions.md).

## Queued actions

Each `QueuedRuleAction` holds what the worker needs to build a `RuleActionContext`:

| Column | Meaning |
|---|---|
| `Id` | The `ActionId`, a version 7 GUID. Handlers use it as their idempotency key |
| `EventId`, `EventKey`, `RuleId` | Where it came from. `RuleId` is not a foreign key: editing or deleting a rule never touches queued actions |
| `ActionIndex` | Position in the rule's `actions` list |
| `Sequence` | Position among all the event's actions. Run order is `QueuedAt`, then `Sequence` |
| `ActionKey` | The handler to run |
| `TargetDeviceId` | The target device's `DeviceHead.Id`, resolved from the rule's device key at dispatch. Null for service actions |
| `Input` | `{ "event": <payload>, "settings": <rule settings> }`, copied at dispatch time |
| `Status`, `AttemptCount`, `NextAttemptAt`, `LastError`, `ErrorType`, `CompletedAt`, `JobId` | The worker's bookkeeping. Rows start `Pending` with 0 attempts |

A unique index on (`EventId`, `RuleId`, `ActionIndex`) means an event's actions can never be queued twice.

## When things go wrong

| Problem | What happens |
|---|---|
| A rule no longer parses (an action it names was removed, hand-edited JSON), its flow mode is invalid, or a device it targets is missing or the wrong type | **That whole rule is skipped** with a warning in the log, never half of it. The event's other rules still run and the event completes. Retrying can't fix bad data |
| The event itself fails: its payload isn't a JSON object, or the save fails | `AttemptCount` goes up, `LastError` is set, and the event stays unprocessed for the next run. Other events carry on |
| An event fails 5 times (`IEventDispatchService.MaxAttempts`) | It's parked: it stays in the outbox with its `LastError` and is no longer picked up. Set `AttemptCount` below 5 to retry it |
| The whole run throws (for example, the database is down) | Logged by the job. The next wake or fallback tries again |
