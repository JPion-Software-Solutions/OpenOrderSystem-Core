# Ordering Configuration

All ordering settings live in the config store (`IConfigurationStore`); keys and defaults are constants in
`Services/Ordering/OrderingConfigKeys.cs`. The legacy `SiteConfig` schedule is **not** used.

Settings are read once per operation (`OrderingSettings.LoadAsync`), so a single operation sees consistent values.
The config store caches values for 2 minutes, so changes can take up to that long to apply.

| Key | Type | Default | Meaning |
|---|---|---|---|
| `site:schedules` | `ScheduleSet` | *none* | The site's opening hours, per channel. **Until a schedule applies, ordering is closed.** See below |
| `site:schedules.overrideRetentionDays` | int | `90` | Days the end-of-day job keeps a schedule override after its date before pruning it. Zero or less keeps only the day just closed. See [Jobs](Jobs/README.md#pruning-schedule-overrides) |
| `site:ordering.acceptingOrders` | bool | `true` | Manual switch that stops all ordering |
| `site:ordering.slots.perPeriod` | int | `4` | Maximum orders per slot (x) |
| `site:ordering.slots.periodMinutes` | int | `15` | Slot length (y) |
| `site:ordering.slots.leadMinutes` | int | `20` | Minimum time between placement and pickup (z). Also how early a queued order is promoted into its stage |
| `site:ordering.slots.holdMinutes` | int | `10` | How long a slot hold lasts before it expires |
| `site:ordering.endOfDay` | `TimeOnly` (`"HH:mm:ss"`) | `00:00:00` | Local time the business day rolls over. Affects order numbering, and how schedule hours are read |
| `site:ordering.businessDayZero` | `DateOnly` (`"yyyy-MM-dd"`) | `2026-01-01` | The site's first business day, which order numbers count from. Initial setup should write it once, locked. **Never change it once an order exists** (see [OrderNumbers](OrderNumbers/README.md)) |
| `site:ordering.confirmation.key` | base64 string | generated | Confirmation number scramble key. Generated and **locked** on first use; never change it (see [OrderNumbers](OrderNumbers/README.md)) |

Local time comes from `ITimeNormalizationService` (the `local_time_zone` key, default UTC).

`OrderingTickJob` reads its run interval from `oos:order_advance_interval_seconds`
(`OrderingConfigKeys.TickIntervalSeconds`, default `20`; zero or less falls back to the default; read it with
`OrderingConfigKeys.GetTickIntervalAsync`). It is read when the schedule is built. Orders move up to one interval
early, and the staff terminal shows "Soon" for that long. See [Stages → The job](Stages/README.md#the-job).

## `site:schedules` format

Models: `Services/Ordering/Timekeeping/Scheduling/` (`ScheduleSet`, `Schedule`, `ScheduleDay`, `ScheduleOverride`).

```json
{
  "version": 1,
  "schedules": [
    {
      "name": "Store",
      "description": "Counter hours",
      "channels": null,
      "days": {
        "Monday":  { "start": "11:00:00", "end": "01:30:00" },
        "Sunday":  { "start": "00:00:00", "end": "00:00:00" }
      },
      "overrides": [
        { "date": "2026-12-24", "day": { "start": "09:00:00", "end": "14:00:00" } },
        { "date": "2026-12-25", "day": { "start": "00:00:00", "end": "00:00:00" } }
      ]
    },
    { "name": "Online", "channels": ["web"], "days": { "Monday": { "start": "11:00:00", "end": "20:00:00" } } }
  ]
}
```

- **`version`** is the shape the value was written in (currently `1`), so a later change can be upgraded on read.
- **Which schedule applies** (`ScheduleSet.Resolve`): the first schedule whose `channels` lists the channel (compared
  ignoring case), otherwise the first **site schedule** (`channels: null`). The site schedule is the business hours.
  No match means closed. Duplicates aren't rejected; the first one wins.
- **`days`** is keyed by weekday name. A missing weekday is closed, and so is a day whose `start` equals its `end`.
- **`overrides`** replace a date's weekday hours: shortened, extended, or closed (`start` equals `end`). `date` is a
  business day. If a date has more than one override, the last one wins. Old ones are pruned by the end-of-day job
  after `site:schedules.overrideRetentionDays`.
- **Times are read in business-day order, starting at `site:ordering.endOfDay`.** With a 02:00 end of day, `11:00`
  to `01:30` closes at 01:30 the next calendar morning, and it still counts as the day it opened. A day whose `end`
  doesn't come after its `start` in that order is closed. With the default midnight end of day, `11:00` to `01:30` is
  closed, because 01:30 belongs to the next business day. An `end` exactly at end of day closes at end of day.
- `end` is not included: slots run from `start` up to, but not including, `end`.
