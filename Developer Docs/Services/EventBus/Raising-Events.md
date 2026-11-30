# Raising events

`ISystemEventBus` (`OutboxSystemEventBus`, a **singleton**) adds events to the transactional outbox. Source:
`Services/EventBus/Events/Interfaces/ISystemEventBus.cs`.

## The rules

- **You pass the event record, not its key.** The bus looks up the key from the record's `[SystemEvent]` attribute,
  by its runtime type.
- **The bus never saves.** It adds an `OutboxEvent` row to the context you pass. Pass the context that holds your
  state change and call `SaveChangesAsync` yourself, so the change and its event commit together or not at all.
- **No save means no event.** If you never save, or the save fails, the event is discarded with your change.
- **An event with no state change still needs a save.** Raise it on a context and save that context.
- **Saving wakes the dispatcher.** The first successful save after a raise wakes it, so the event is handled at
  once. A save that fails doesn't wake it. See [Dispatching](Dispatching.md).
- An unregistered event type throws `InvalidOperationException`. That's a programming error, not bad input.

## `Raise` or `RaiseOnceAsync`

| Method | Use for | Id |
|---|---|---|
| `Raise(db, evt)` | Events caused by a state change that happens once, such as an order being saved | New version 7 GUID |
| `RaiseOnceAsync(db, evt, dedupeKey, ct)` | Events that must exist only once per occurrence, such as scheduled events. A Quartz job can fire twice | Deterministic: SHA-256 of `<eventKey>:<dedupeKey>`, as a version 8 GUID |

`RaiseOnceAsync` adds nothing if an event with the same Id is already in the database or already added to `db`.
It returns `RaiseOnceResult(Id, Raised)`, where `Raised` is `false` when the event already existed. The
`dedupeKey` names the occurrence, such as the business date in ISO format, and must not be blank.

## Examples

With a state change (from `OrderPlacementService`):

```csharp
db.Orders.Add(order);
_events.Raise(db, OrderPlaced.From(order));
await db.SaveChangesAsync();          // the order and its event commit together
```

Once per occurrence, with no other change, as in a scheduled job:

```csharp
var closed = new BusinessDayClosed(businessDate);
var dedupeKey = businessDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

var result = await _events.RaiseOnceAsync(db, closed, dedupeKey, ct);
if (result.Raised)
    await db.SaveChangesAsync(ct);    // nothing to save when it was already raised
```

## Defining an event

An event is an immutable record in its domain's `Events/` folder (for example `Services/Ordering/Events/`):

```csharp
[SystemEvent("order.placed",
    DisplayName = "Order Placed",
    Description = "A new order was placed, from any channel.")]
public sealed record OrderPlaced(Guid OrderId, int OrderNumber) : ISystemEvent;
```

- **The key** is lowercase and dot-separated, and names what happened (`order.placed`), never what to do about it
  (`print.ticket`). Deciding that is the rules' job. It must be unique, not blank, and at most 100 characters
  (`OutboxEvent.EventKeyMaxLength`). Breaking any of these fails startup.
- **Keep the payload thin:** the Ids of what changed, plus the facts rules route on. Handlers load the rest.
- **Adding fields is safe. Renaming or removing one breaks** the rules and handlers that use it.
- The attribute isn't inherited, so a record derived from an event needs its own `[SystemEvent]`.
- **It must be readable back from JSON**, because handlers deserialize it from the payload. A positional record
  is always fine. Startup fails for a type that can't be read at all, such as a class with two constructors and
  no `[JsonConstructor]`, rather than letting every handler that reads it fail later.
- Nothing needs registering. `AddOosEventBusServices` finds every `[SystemEvent]` class in the loaded assemblies
  at startup, so load plugin assemblies before calling it.

## Ordering

Events are processed in `OccurredAt` order. Never sort by `Id`: `RaiseOnceAsync` Ids are hashes and sort randomly,
and SQL Server doesn't sort `uniqueidentifier` in creation order anyway.
