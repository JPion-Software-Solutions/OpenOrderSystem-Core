# IOrderStageService

`Services/Ordering/Stages/`, implemented by `OrderStageService` (scoped). Driven by `Services/Ordering/Jobs/OrderingTickJob.cs`.

Moves orders out of the queue into their stage chain, then along it, and lays chains out for stage-level views.
Chains themselves are created and changed only through [`IOrderStageChainEditor`](#iorderstagechaineditor).

## Chains

Stages belong to a chain (`OrderStageHeader`). Orders only ever move along **main chains**. A **shadow chain** is a
second, usually coarser, view of one main chain, such as a customer board that shows "In progress", "Ready" and
"Done" instead of every prep stage, or a management view of "Active" and "Done". Each shadow stage **rolls up**
every main-chain stage after the previous shadow stage's anchor, up to and including its own `ShadowAnchorStageId`.
A shadow only shortens or relabels stages that exist: every order shows up on it. An order's shadow stage is worked
out from its main-chain stage, never stored. Shadows of shadows aren't supported.

Main: Received → Prep → Cook → Ready → Done  
Shadow: In progress (anchor Cook: Received, Prep, Cook) → Ready (anchor Ready) → Done (anchor Done)

## Chain rules

A chain is a funnel: one way in, one way out, no branches. A site with differing processes uses several chains,
actions or terminals, never a branching chain. `OrderStageChainRules.Check` (pure, no database) returns every
problem as an `OrderStageChainProblem` (`Code`, `Message` for staff, `StageId` or `null` for the whole chain).

| Rule | Code |
|---|---|
| At least 2 stages | `TooFewStages` |
| At most 6 stages on a main chain; a shadow at most as many as its main chain | `TooManyStages` |
| Exactly one `IsInitial` stage and exactly one `IsTerminal` stage, and not the same stage | `InitialStageCount`, `TerminalStageCount`, `InitialIsTerminal` |
| Links go both ways, stay in the chain, and stop at the ends | `BrokenLink` |
| One path from the initial stage through every stage to the terminal stage | `NotOnePath` |
| Stage names not blank and unique in the chain (case and spaces ignored) | `BlankName`, `DuplicateName` |
| Main chains: no anchors; auto-advance more than 0 minutes and never on the terminal stage | `AnchorOnMainChain`, `InvalidAutoAdvance` |
| Shadows: the main chain exists and is a main chain | `MainChainMissing`, `ShadowOfShadow` |
| Shadows: every stage anchored to a distinct main-chain stage, in main-chain order | `MissingAnchor`, `AnchorNotOnMainChain`, `DuplicateAnchor`, `AnchorsOutOfOrder` |
| Shadows: the terminal stage is anchored to the main chain's terminal stage | `TerminalNotCovered` |

The cap of 6 is for staff more than layout: every extra stage is one more step to forget to move an order along.

`OrderStageChainView.Problems` / `IsValid` run the same check on every loaded chain. A view of an invalid chain still
lays out what it can, but the terminal setup wizard doesn't offer it and `TerminalConfigValidator` rejects it. The
job keeps moving orders on an invalid chain so they aren't stranded.

Placement only accepts a main chain's `IsInitial` stage as the entry stage.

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

## IOrderStageChainEditor

`Services/Ordering/Stages/`, implemented by `OrderStageChainEditor` (scoped). The only writer of `OrderStageHeader`
and `OrderStage`. Nothing it saves breaks the chain rules, and each call is all or nothing.

| Method | Behavior |
|---|---|
| `SaveChainAsync(OrderStageChainDraft)` | Creates a chain (`HeaderId` null) or replaces an existing one's name, description and stages. Stages are listed in chain order, and **position is the contract**: the editor sets the links and the `IsInitial`/`IsTerminal` flags from it (structural flags in the draft are ignored). A stage with an `Id` must already be on the chain; stages left out are deleted. `ShadowOfHeaderId` is fixed at creation. |
| `DeleteChainAsync(headerId)` | Deletes a chain and its stages. |

Both return `OrderStageChainEditResult` (`Status`: `Success`, `NotFound`, `Invalid` with `Problems`, `StorageError`).
Besides the rules above, a change is refused (`Invalid`) when:

- a stage being removed, or a chain being deleted, is protected (`Protected`);
- a stage being removed has orders on it (fulfilled orders stay on the terminal stage) or queued orders waiting to
  enter it (`StageInUse`);
- a main-chain change would break one of its shadows that was valid before, or a main chain with shadows is deleted
  (`BreaksShadow`): change or delete the shadow first;
- the draft is malformed: a stage from another chain, a stage listed twice, or a chain changing kind (`InvalidDraft`).

Draft `Metadata` (such as a stage's hue) replaces the stage's metadata; `null` keeps it, an empty dictionary clears it.
`AutoCompleteTime` is dropped on shadow stages and `ShadowAnchorStageId` on main stages.

Each save runs in a transaction in two steps (clear every link and insert new stages unlinked, then delete removed
stages and set the final links), because the links are unique one-to-one foreign keys.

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

- **Deleting a stage leaves past orders' history without its name.** `StageHistory` keeps only stage IDs (no
  foreign key), so history entries for a deleted stage can't be named. A stage some order still sits on can't be deleted at all, which includes the terminal stage of any
  chain that has completed orders.
- **Two edits of the same chain at the same moment:** the last one wins.

- **Last write wins** when the job and a staff action update the *same* order at the same moment without
  removing a row (for example both advancing it). The order can end up with a duplicate history entry.
- Canceled orders aren't skipped yet; the cancel/comp/waste lifecycle isn't designed.
