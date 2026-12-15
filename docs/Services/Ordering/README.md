# Ordering

Takes a customer from an empty cart to a fulfilled order: carts, order placement, the pickup-time
queue, and stage advancement. Also reads orders back for live views and aggregates them into reports.
Ordering processes every order, whatever channel it comes from.

**Source:** `Services/Ordering/`  
**Models:** `Data/DataModels/V2/Ordering/`  
**Design:** [`Design Docs/OOS-Ordering-Service.md`](../../../../Design%20Docs/OOS-Ordering-Service.md) (status: design in progress)

## Implementation status

| Component | Status | Docs |
|---|---|---|
| Cart service and cache | **Built** | [CartServices](CartServices/README.md) |
| Timekeeping (slots, holds, ASAP, accepting orders) | **Built** | [Timekeeping](Timekeeping/README.md) |
| Order placement (cart → order) | **Built** | [Placement](Placement/README.md) |
| Order and confirmation numbers | **Built** | [OrderNumbers](OrderNumbers/README.md) |
| Queue promotion, auto-advance, staff promote/advance, chain views | **Built**; run by `OrderingTickJob` | [Stages](Stages/README.md) |
| Order queries (single orders, queue, stages, stage boards) | **Built** | [Queries](Queries/README.md) |
| Order reports (sections built on demand through `OrderReportBob`) | **Built** | [Reporting](Reporting/README.md) |
| Configuration keys | — | [Configuration.md](Configuration.md) |
| Stage chain rules and the chain editor (`IOrderStageChainEditor`) | **Built**; no UI yet | [Stages](Stages/README.md#chain-rules) |
| Stage entry/exit effects (tickets, sounds, notifications) | **Not built** | — |
| Stage setup UI | **Not built** (comes with initial setup) | — |
| Cancel / comp / waste | **Not designed**; the flags exist and reports count them, but nothing sets them | — |
| End-of-day job (raises `business-day.closed`) | **Built**; nothing processes the event until the event bus dispatcher exists | [Jobs](Jobs/README.md) |
| V2 API | **Not built**; this slice stops at the service layer | — |

Every built service above is registered by `AddOosOrderingServices` (`Services/__BuilderExtensions/OrderingBuilderExtensions.cs`),
which also registers the catalog and scans for report sections. It needs the database, configuration and event bus
groups, which the boot mode adds itself.

## Domain models

All live in `Data/DataModels/V2/Ordering/` and already have tables in the V2 migrations.

| Model | Purpose |
|---|---|
| `Cart` | A persisted cart: JSON `DraftOrder`, `LastActive`, `IsDisposed`, `OrderConfirmation`. Managed only by the cart services. |
| `OrderHeader` | One order: `OrderNumber` (int, `xxxxxyyy`), `AssignedTimeSlot`, `CurrentStageId`, `StageAdvanceTime`, `Flags` (`IsCanceled`, `IsWaste`, `IsComp`, `IsQueued`, `IsFulfilled`), `OrderOrigin`, comments, metadata, owned `StageHistory`. |
| `OrderLine` | One line on an order, with its display data frozen: `ProductName`, `VariantName`, `UnitPrice`, `Quantity`, `SelectedOptionsJson` (`OrderLineOption` records), plus `ProductSnapshotId`. |
| `CustomerRecord` | Customer contact and notification preferences captured at placement. |
| `OrderQueue` | Orders waiting for their time slot: `OrderHeaderId`, `ScheduledFor` (the slot), `EntryStageId` (the stage it enters on promotion). |
| `OrderStageHeader` | A stage chain: one initial stage, one terminal stage, one path between them, 2 to 6 stages ([rules](Stages/README.md#chain-rules)). A **main chain** (`ShadowOfHeaderId` null) is what orders move along. A **shadow chain** is a coarser view of one main chain, such as a customer board, and is never entered. |
| `OrderStage` | A user-defined workflow stage in one chain (`HeaderId`). Stages form a doubly-linked list (`PreviousStageId`/`NextStageId`) with `OrderStageFlags` (`IsInitial`, `IsTerminal`, `IsOrderLocked`, `PrintsOrderTicket`, `PlaysAudibleSound`, `NotifiesCustomerOnStart`/`OnFinish`, `IsCollapsed`) and an optional `AutoCompleteTime`. A shadow stage's `ShadowAnchorStageId` is the last main-chain stage it rolls up. |
| `OrderStageHistory` | Owned by `OrderHeader`: `StageId`, `EnteredAt`, `ExitedAt`. |

`TimeSlot.cs` also exists in this folder but is **not** in `OosDbContext`, and it stores holds as rows
(`HeldInCart`), which contradicts the in-memory holds [timekeeping](Timekeeping/README.md) uses. It is dead code.

## End-to-end flow

1. **Cart:** the client builds a draft through [`ICartService`](CartServices/ICartService.md). Names, prices and
   included options are frozen from the catalog as items are added.
2. **Pickup time:** [`ITimekeepingService`](Timekeeping/README.md) lists slots; the client holds one for the cart
   (or ASAP).
3. **Place:** [`IOrderPlacementService.PlaceOrderAsync`](Placement/README.md) writes the order in one transaction,
   queues it for its slot, and closes the cart. The customer gets the confirmation number.
4. **Promote:** the [ordering tick job](Stages/README.md#the-job) moves the order into its entry stage once its slot is within
   the lead time (or staff pull it in early).
5. **Advance:** stages advance on their timers or by staff, until the order enters a terminal stage and is
   marked fulfilled.
6. **Read and report:** [`IOrderQueryService`](Queries/README.md) serves live views of the queue and stages, and
   [`IOrderReportingService`](Reporting/README.md) aggregates a period's orders.

## Events

Declared in `Services/Ordering/Events/` and raised through `ISystemEventBus`.

| Key | Record | Raised by |
|---|---|---|
| `order.placed` | `OrderPlaced` | Placement, in the same transaction as the order |
| `business-day.closed` | `BusinessDayClosed(BusinessDate)` | Nothing yet; raise with `RaiseOnceAsync`, keyed by the ISO date |

## Ownership rules (from the design)

- The ordering service is the **only writer** to `OrderHeader`, `OrderLine`, `CustomerRecord` and `OrderQueue`.
- Ordering **never creates snapshots**. It stamps the catalog's current snapshot ID onto each line.
- **Every order goes through the queue**, ASAP orders included.

## SQLite and `DateTimeOffset`

SQLite has no `DateTimeOffset` type, and EF can't translate comparisons or sorting on the default text storage.
`SqliteOosDbContext` (`Data/Providers/ProviderDbContexts.cs`) therefore stores every `DateTimeOffset` as a
sortable 64-bit integer (`DateTimeOffsetToBinaryConverter`), which keeps the original offset. SQL Server and
Postgres use their native types. Any new `DateTimeOffset` property gets this automatically.

## Known issues

- **A new `CustomerRecord` attached only through a navigation property is updated instead of inserted.**
  `CustomerRecord.Id` is set when the object is created (`= Guid.NewGuid()`), so when EF finds the record through
  `order.CustomerRecord` on a tracked order, it assumes the row already exists and issues an `UPDATE`. The save
  then fails with `DbUpdateConcurrencyException` ("expected to affect 1 row(s), but actually affected 0").
  `OrderPlacementService` avoids this by calling `db.CustomerRecords.Add(customer)` explicitly, so nothing is broken
  today, but any new code that creates a customer must do the same. **To fix in a later patch:** make adding a
  customer through the navigation insert it, for example by configuring the key's value generation or dropping the
  initializer so EF assigns the key on `Add`, with a test that attaches a new customer through `order.CustomerRecord`.
  Most other V2 models (`OrderHeader`, `OrderLine`, `OrderStage`, `OrderQueue`, the catalog models, `DeviceHead`)
  initialize their `Guid` keys the same way and share the trap; check them in the same patch.
