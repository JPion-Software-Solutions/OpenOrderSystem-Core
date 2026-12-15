# IOrderQueryService

`Services/Ordering/Queries/`, implemented by `DatabaseOrderQueryService` (scoped).

Finds orders and lays them out for live views such as the staff terminal or a customer status board: one order,
the queue, one stage, or a whole stage chain. Aggregate figures belong to the [reporting service](../Reporting/README.md).

Every result is an untracked DTO snapshot, so nothing read here can change an order. Changes go through the
[stage](../Stages/README.md) and [placement](../Placement/README.md) services. How often a view refreshes is up to the
UI and API layers.

## Methods

| Method | Returns |
|---|---|
| `GetCurrentBusinessDayAsync()` | The store's current business day, for an `OrderStageFilter`. |
| `GetOrderAsync(orderId)` | `OrderDetail`, or `null`. |
| `GetOrderByNumberAsync(orderNumber)` | `OrderDetail` by plain order number, or `null`. |
| `GetOrderByConfirmationNumberAsync(confirmationNumber)` | `OrderDetail` by the customer's confirmation number, or `null` if the number is out of range or matches nothing. |
| `GetQueueAsync()` | Every queued order as `OrderSummary`, soonest `ScheduledFor` first, then by order number. Each has `Queue` set. |
| `GetStageChainsAsync()` | Every chain as `OrderStageChainSummary` (`HeaderId`, `Name`, `Description`, `ShadowOfHeaderId`, `IsShadow`), main chains first, then by name. No stages or orders. |
| `GetOrdersInStageAsync(stageId, filter?)` | The orders in one stage, by time slot then order number, or `null` if there is no such stage. |
| `GetStageBoardAsync(headerId, filter?)` | `OrderStageBoard`: a whole chain with its orders sorted into its stages, or `null` if there is no such chain. |

The stage methods take either chain type. A **shadow** stage holds the orders on every main-chain stage it covers,
and a shadow board resolves each order from its main-chain stage. Both use `IOrderStageService.GetChainViewAsync`,
so every stage-level view places orders the same way. On a board, orders that don't appear in the chain (only
possible on a chain that breaks the [chain rules](../Stages/README.md#chain-rules)) are left out. Stages are listed in chain order from the stage
flagged `IsInitial`.

## Filtering stages: `OrderStageFilter`

Orders stay in a chain's terminal stage once complete, so an unfiltered terminal stage returns every completed
order ever.

| Property | Effect |
|---|---|
| `BusinessDay` | Only orders placed on that business day (from the order number, not the slot or completion time). `null` means any day. |
| `BusinessDayLimitsCompletedOnly` | When true, `BusinessDay` only limits fulfilled orders, and every order still in progress is returned. |

A staff terminal usually wants every active order plus today's completed ones:

```csharp
var today = await queries.GetCurrentBusinessDayAsync();
var board = await queries.GetStageBoardAsync(chainId, new OrderStageFilter
{
    BusinessDay = today,
    BusinessDayLimitsCompletedOnly = true
});
```

`OrderStageFilter.None` (the default) applies no filtering. A business day outside the order number range throws
`ArgumentOutOfRangeException`.

## DTOs (`Queries/Dto/`)

| Type | Holds |
|---|---|
| `OrderSummary` | What a list or board shows: `Id`, `OrderNumber`, `OrderDate`, `AssignedTimeSlot`, `OrderOrigin`, `Flags`, `CustomerName`, `CustomerShortName` (first name and last initial), `OrderComments`, `CurrentStageId`/`Name`, `StageEnteredAt`, `StageAdvanceTime` (`null` when the stage needs staff), `ItemCount`, `Subtotal`, `Lines` (a card lists them), `Queue`. |
| `OrderQueueInfo` | For a queued order: `ScheduledFor`, `EntryStageId`/`Name`, `QueuedAt`. |
| `OrderDetail` | `OrderSummary` plus `ConfirmationNumber`, `Customer`, `StageHistory` (oldest first; the last entry is open while the order is in it) and `Metadata`. |
| `OrderLineView` | One line: product and variant names as placed, `UnitPrice` (options included), `Quantity`, `LineTotal`, `LineComments`, `Options`. `ProductId` is `null` if the product was deleted. |
| `OrderStageChainSummary` | One chain without its stages, for listing and picking chains. |
| `OrderStageBoard` / `OrderStageColumn` | A chain (`HeaderId`, `Name`, `IsShadow`) and its stages, each with its effective `Flags` and its orders. On a shadow chain, order-scoped flags are dropped. View-scoped flags such as `IsCollapsed` are for the view to act on. |

`Subtotal` is the sum of line totals before order-level adjustments such as promotions, the same figure the
reports use. A deleted stage shows as an empty name in `StageHistory`.

## Known issues

- **Lines have no stored position.** `Lines` are sorted by product name, then variant name, so the
  order they were added to the cart is lost. Whether to add a position column is undecided.
