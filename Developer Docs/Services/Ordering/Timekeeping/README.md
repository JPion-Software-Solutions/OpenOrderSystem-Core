# ITimekeepingService

`Services/Ordering/Timekeeping/`, implemented by `TimekeepingService` (**singleton**).

Pickup slots: which exist, how full they are, holding one for a cart, and whether ordering is open. Owns no
tables. Placed orders are counted from `OrderHeader.AssignedTimeSlot`; holds live in memory.
Settings: [Configuration.md](../Configuration.md). Hours come from the schedule for the channel in `site:schedules`
(see [the format](../Configuration.md#siteschedules-format)). Every method that depends on hours takes an optional
`channel`, normally the order origin. `null` uses the site schedule.

## Slots

For a business day, slots start at the day's `start` time and repeat every `periodMinutes` up to (not including)
`end`. Hours that run past midnight, up to end of day, belong to the business day they started on. Each slot's
capacity is `perPeriod`, shared by every channel. A slot time skipped by a daylight-saving change is left out.

**Remaining capacity** = capacity − non-cancelled orders already in the slot − other carts' live holds.
A slot is **selectable** when capacity remains and it is at least `leadMinutes` away.

## Methods

| Method | Behavior |
|---|---|
| `IsAcceptingOrdersAsync(channel?)` | `true` when the switch is on, a staff terminal is online, and the current time is within the current business day's hours for the channel. The terminal check is a stub that always returns `true` until the device communication service can report it. |
| `GetChannelStatusesAsync()` | For the current business day: the site schedule (`Channel = null`), then each channel any schedule lists, once. Each has the schedule that applies, today's `Opens`/`Closes` (UTC; `null` when closed all day), and `IsAcceptingOrders`, the same answer as `IsAcceptingOrdersAsync(channel)`. |
| `GetSlotsAsync(DateOnly businessDay, channel?)` | Every slot for that day with `Capacity`, `Remaining` and `IsSelectable`. Times are UTC. Empty if the day is closed or no schedule applies. |
| `HoldSlotAsync(cartId, requested, channel?)` | Holds a slot for the cart, replacing any hold it already has. `requested = null` means ASAP: the first selectable slot today. Otherwise `requested` must be a slot start from `GetSlotsAsync` and at least the lead time away. Only today's business day can be held. |
| `GetHold(cartId)` | The cart's live hold, or `null`. |
| `ClaimHold(cartId)` / `CompleteHold` / `UnclaimHold` | Used by placement. See below. |
| `ReleaseHold(cartId)` | Drops the cart's hold. |
| `GetLeadTimeAsync()` | The configured lead time. |

`HoldSlotAsync` results: `Held` (with the hold and its expiry), `NotAcceptingOrders`, `InvalidSlot` (not a slot
today, or inside the lead time), or `Unavailable` (full, or no ASAP slot left). Every failure has a
customer-presentable `Message`.

## Ping

`AddOosOrderingServices` calls `TimekeepingService.RegisterPing()`, which adds `Accepting_Orders` to the ping
response (`/api/v2/system/ping` and the legacy ping routes). It comes from `GetChannelStatusesAsync`, keyed by
channel, with the site schedule as `*`. It's read on every ping. Ping is unauthenticated, so channel and schedule
names are public.

```json
"Accepting_Orders": {
  "*":   { "schedule": "Store", "opens": "2026-11-29T12:00:00+00:00", "closes": "2026-11-30T03:00:00+00:00", "isAcceptingOrders": true },
  "web": { "schedule": "Web",   "opens": "2026-11-29T13:00:00+00:00", "closes": "2026-11-30T02:30:00+00:00", "isAcceptingOrders": false }
}
```

## Holds

- One per cart, kept in memory and lost on restart. A customer whose hold disappears gets `SlotUnavailable` at
  checkout and simply picks a time again.
- Expire after `holdMinutes`. Expired holds stop counting immediately.
- Placing holds is serialized, so two carts can't both take the last space in a slot.
- **Claiming:** placement claims the hold before writing the order. A claimed hold can't be claimed again
  (blocking double submits), doesn't expire, and still counts against capacity. On success placement completes
  it (removes it); on failure it's unclaimed with a fresh expiry, so the customer keeps their slot and can retry.

## Typical flow

```csharp
var slots = await timekeeping.GetSlotsAsync(today);                    // show the customer selectable slots
var hold  = await timekeeping.HoldSlotAsync(cartId, chosenSlot);       // or null for ASAP
// ... customer finishes checkout ...
var result = await placement.PlaceOrderAsync(cartId, entryStageId, origin);   // consumes the hold
```

## Known issues

- **Single instance only.** Holds are in memory, like the cart cache.
- **A hold doesn't remember its channel.** Placement checks the order origin's hours, but it doesn't check that the
  hold's slot is inside them. This only matters when channels have different schedules.
