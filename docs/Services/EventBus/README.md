# Event Bus

Turns things that happen in OOS into actions, such as printing a ticket or sending an email, through rules that are
stored as data. Code that changes state raises an **event** describing what happened. **Rules** decide what to do
about it, and **action handlers** do the work.

**Source:** `Services/EventBus/`  
**Models:** `Data/DataModels/V2/EventBus/` (`OutboxEvent`, `EventRule`, `QueuedRuleAction`)  
**Registration:** `AddOosEventBusServices` (`Services/__BuilderExtensions/EventBusBuilderExtensions.cs`)

## Layout

Each folder is its own namespace (`OpenOrderSystem.Core.Services.EventBus.<Folder>`), with its interfaces in an
`Interfaces/` subfolder and namespace.

| Folder | Holds |
|---|---|
| `Events/` | Defining and raising events: `ISystemEvent`, `[SystemEvent]`, `ISystemEventBus` (`OutboxSystemEventBus`), the event catalog |
| `EventRules/` | Reading and validating rules: `EventRuleParser`, `IEventRuleValidationService` |
| `Actions/` | Writing action handlers: `IRuleActionHandler`, `[RuleAction]`, `RuleActionContext`, `RuleActionResult`, `RuleActionSettings`, the action catalog |
| `Dispatch/` | Outbox → queued actions: `IEventDispatchService`, its wake signal |
| `Worker/` | Queued actions → handlers: `IRuleActionWorkerService`, its wake signal |
| `Retention/` | Deleting finished records: `IEventBusRetentionService` |
| `Diagnostics/` | The ping-pong test: `debug.ping`, `debug.pong`, `BootPingTask` |
| `Jobs/` | The Quartz jobs: `EventDispatchJob`, `RuleActionWorkerJob`, `EventBusRetentionJob` |
| *(root)* | `EventBusConfigKeys`, and `QuartzJobWake` (internal), which both wake signals share |

A handler author usually needs only `Actions` and `Actions.Interfaces`; code raising events needs `Events.Interfaces`.

## Pipeline

```
state change + event ──(same transaction)──▶ outbox ──▶ dispatcher ──(matches rules)──▶ action queue ──▶ worker ──▶ handler
```

1. **Raise:** code adds the event to the outbox in the same `OosDbContext` as its change and saves both together.
   See [Raising events](Raising-Events.md).
2. **Dispatch:** the dispatcher reads unprocessed outbox rows in `OccurredAt` order, matches each against the
   enabled `EventRule`s for its key in `Priority` order, and queues the matching rules' actions as
   `QueuedRuleAction` rows. The save that raised an event wakes it. See [Dispatching](Dispatching.md).
3. **Run:** the action worker runs each queued action through its `IRuleActionHandler`, retrying transient
   failures and dead-lettering the rest. The dispatcher wakes it. See [Running actions](Running-Actions.md).

## Implementation status

| Component | Status | Notes |
|---|---|---|
| Event definitions and `ISystemEventCatalog` | **Built** | Found by scanning for `[SystemEvent]` at startup |
| `ISystemEventBus` (`OutboxSystemEventBus`) | **Built** | `Raise` and `RaiseOnceAsync`. See [Raising events](Raising-Events.md) |
| `EventRule` model, parser and `IEventRuleValidationService` | **Built** | Save-time validation of a rule's fields, trigger, actions and target devices |
| Rule action handlers and `IRuleActionCatalog` | **Built** | Found by scanning for `[RuleAction]`, registered as keyed scoped services |
| Dispatcher (`IEventDispatchService`, `EventDispatchJob`) | **Built** | Woken after every save that raised an event, with a 15 second fallback. See [Dispatching](Dispatching.md) |
| Action queue (`QueuedRuleAction`) | **Built** | Written by the dispatcher |
| Action worker (`IRuleActionWorkerService`, `RuleActionWorkerJob`) | **Built** | Up to 4 at once, 5 tries 30 s apart, 30 s timeout per run. See [Running actions](Running-Actions.md) |
| Retention (`IEventBusRetentionService`, `EventBusRetentionJob`) | **Built** | Daily at end of day. See [Retention](#retention) |

## Events today

| Key | Record | Raised by |
|---|---|---|
| `order.placed` | `Services/Ordering/Events/OrderPlaced.cs` | `OrderPlacementService`, in the transaction that saves the order |
| `business-day.closed` | `Services/Ordering/Events/BusinessDayClosed.cs` | `EndBusinessDayJob`, at the configured end of day. See [Ordering jobs → End of day](../Ordering/Jobs/README.md#end-of-day) |
| `debug.ping` | `Services/EventBus/Diagnostics/DebugPing.cs` | The "Event Bus Ping" post-boot task, in Development only. See [Ping-pong check](#ping-pong-check) |

## Rules and actions

- An **`EventRule`** names an event key and has a priority, flags (`Disabled`, flow mode) and a versioned JSON body
  holding a trigger condition and a list of actions with their settings. Rules are data, so routing can change
  without a restart.
- An **action handler** is a class with `[RuleAction("key", kind)]` that implements `IRuleActionHandler`.
  `Device` actions queue a job for a target device type. `Service` actions do server-side work directly.
- **Handlers must be idempotent.** Execution is at least once, so use `RuleActionContext.ActionId` as the
  idempotency key for anything a handler produces.
- **Validation** (`IEventRuleValidationService`) reports every problem in a rule in one list, with paths such as
  `trigger.all[0].op` or `actions[1].target`. It never throws for an invalid rule.

## Known issues

- **The handlers are still stubs.** `print.ticket`, the terminal actions and the email actions check their
  settings and return success without printing, notifying or sending. They need the real device job queue and
  the email rendering to land first.

- **`RaiseOnceAsync` dedupe isn't race-proof across app instances.** OOS runs one instance per store, so this is
  accepted. With several instances, the primary key still blocks a duplicate row, at the cost of a failed save.

## Retention

`EventBusRetentionJob` (an `IOosJob`) runs daily at the site's end of day (`site:ordering.endOfDay`, in the site's
time zone) and deletes finished records in batches of 500:

| Record | Kept for | Config key |
|---|---|---|
| Processed outbox events, succeeded actions | 30 days after they finished | `oos:eventbus.retentionDays` |
| Dead-lettered (`Failed`) actions | 90 days after they failed | `oos:eventbus.deadLetterRetentionDays` |

- **Zero or less keeps that kind of record forever.**
- The periods are read on every run, so a change applies at the next end of day. A change to the end of day itself
  applies at the next schedule rebuild.
- **Never deleted:** unprocessed events (including ones parked after too many tries) and `Pending` actions.
  They're work still to do, or problems someone needs to see.
- An action can outlive its event, because its `Input` is a copy of the event.

## Ping-pong check

In Development, every boot runs the **Event Bus Ping** post-boot task (`Diagnostics/BootPingTask.cs`). It raises
`debug.ping`, and a rule runs the `debug.pong` action, which logs:

```
PONG: pong (event debug.ping <id>, rule <id>, action <id>, attempt 1) {"bootedAt":"...","machineName":"..."}
```

Seeing that line means raising, waking, dispatch, the action queue and the worker all work.

- **The rule is data.** The task creates it only when no `debug.ping` rule exists. Edit the message or disable the
  rule like any other; a deleted one comes back on the next boot.
- **`debug.pong` works with any event.** Point a rule at a real event (for example `order.placed`) with
  `{ "action": "debug.pong", "settings": { "message": "..." } }` to watch that event go through the bus.
- Outside Development nothing raises `debug.ping`, but the event and action stay registered.
