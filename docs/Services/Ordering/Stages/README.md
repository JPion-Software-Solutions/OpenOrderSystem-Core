# IOrderStageService

`Services/Ordering/Stages/`, implemented by `OrderStageService` (scoped). Driven by `Services/Ordering/Jobs/OrderingTickJob.cs`.

Moves orders out of the queue into their stage chain, then along it, and lays chains out for stage-level views.

## Chains

Stages belong to a chain (`OrderStageHeader`). Orders only ever move along **main chains**. A **shadow chain** is a
second, usually coarser, view of one main chain, such as a customer board that shows "In progress" and "Ready"
instead of every prep stage. Each shadow stage covers a run of main-chain stages starting at its
`ShadowAnchorStageId`. An order's shadow stage is worked out from its main-chain stage, never stored. Shadows of
shadows aren't supported.

Order-scoped flags (ticket, sound, notifications, terminal) act on orders and so only mean something on a main
chain. View-scoped flags such as `IsCollapsed` are for views.

## Entering a stage

Every move (promotion or advance) does the same thing:
- Closes the open `StageHistory` entry (`ExitedAt = now`) and appends a new one.
- Sets `CurrentStageId`.
- Sets `StageAdvanceTime` to now + the stage's `AutoCompleteTime` (minutes), or `null` if the stage requires
  manual progression.
- If the stage is flagged **`IsTerminal`**, the order is marked **`IsFulfilled`**: it is complete, and no
  advance time is set.

Stage effects (ticket printing, sounds, customer notifications) are **not implemented yet**.

## Methods

| Method | Behavior |
|---|---|
| `PromoteDueOrdersAsync(lookahead)` | Promotes every queued order where `ScheduledFor − leadTime <= now + lookahead` into its `EntryStageId` stage: clears `IsQueued`, enters the stage, deletes the queue row. Returns the count. |
| `AdvanceDueOrdersAsync(lookahead)` | Advances every active order whose `StageAdvanceTime` is at most `now + lookahead` to its stage's `NextStage`. If the stage has no next stage, the advance time is cleared (and a warning logged) so it isn't retried every tick. Returns the count. |
| `PromoteNowAsync(orderId)` | Staff early promotion. `NotQueued` if the order isn't in the queue. |
| `AdvanceNowAsync(orderId)` | Staff manual advance. `NotActive` if still queued, `AtFinalStage` if the stage has no next stage. |
| `GetChainViewAsync(headerId)` | An untracked `OrderStageChainView` of a main or shadow chain, or `null`. |

The manual methods return `OrderStageResult` (`Status`, `OrderId`, `StageId` after the move, `Message`).

`OrderStageChainView` is what every stage-level view builds on, including
[`IOrderQueryService`](../Queries/README.md)'s boards. It has the chain's `Stages` in order from the `IsInitial`
stage (unreachable stages are left out), and `Resolve(mainStageId)` gives the stage of this chain an order appears
in, or `null`. On a main chain every stage resolves to itself.

## The job

`OrderingTickJob` (`Services/Ordering/Jobs/`) is an always-enabled `IOosJob`, not listed in the schedule manifest.
Each run promotes due orders, then advances due orders, then sweeps expired carts if 5 minutes have passed since the
last sweep. Each step has its own try/catch, so one failing doesn't skip the others, and runs never overlap
(`[DisallowConcurrentExecution]`). The interval comes from `oos:order_advance_interval_seconds` (default 20), read
when the schedule is built, so a change applies on the next rebuild.

Each run looks one interval ahead: it passes the interval as the `lookahead`, so an order due before the next run moves
on this one. Orders move up to one interval early instead of up to one interval late. An order moved early enters its
stage when it's moved, not at its due time. The staff terminal masks this by showing "Soon" on a countdown in its last
interval, instead of a time the order may not wait for.

If a batch collides with a staff action on the same order (for example the queue row was already removed by an
early promotion), the whole batch is dropped and picked up again on the next run.

## Known issues

- **Last write wins** when the job and a staff action update the *same* order at the same moment without
  removing a row (for example both advancing it). The order can end up with a duplicate history entry.
- Canceled orders aren't skipped yet; the cancel/comp/waste lifecycle isn't designed.
