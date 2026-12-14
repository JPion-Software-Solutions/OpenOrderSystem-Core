# Ordering jobs

`Services/Ordering/Jobs/`. Both jobs are always enabled. They're `IOosJob`s found by scanning, not listed in the
schedule manifest, and they schedule themselves from the config store (see [Scheduling](../../QuartzScheduler/README.md)).

| Job | Runs | Docs |
|---|---|---|
| `OrderingTickJob` | Every `oos:order_advance_interval_seconds` (default 20) | [Stages → The job](../Stages/README.md#the-job) |
| `EndBusinessDayJob` | Daily at end of day | Below |

## End of day

`EndBusinessDayJob` closes the business day by raising `business-day.closed` (`BusinessDayClosed`, carrying the
business date). What happens on close, such as reports, is up to the event's rules. It doesn't touch orders.

- **When:** daily at `site:ordering.endOfDay`, to the minute (seconds are ignored), in the site's local time zone
  (`local_time_zone`). Both are read when the schedule is built, so a change takes effect on the next rebuild.
- **Which day:** the business day 1 ms before the run's **scheduled** fire time, not the current time.
  - A missed run, for example while the app was down, runs once as soon as it can and still closes the day it was
    scheduled for.
  - If daylight saving skips the end-of-day time (02:00 on the US spring-forward day) and Quartz fires after the
    gap, 1 ms before that is still before the gap, so it closes the right day.
- **Once per day:** raised with `RaiseOnceAsync`, keyed by the business date (`yyyy-MM-dd`), so firing twice for a
  day closes it once. See [Raising events](../../EventBus/Raising-Events.md).
- Runs never overlap (`[DisallowConcurrentExecution]`).

### Pruning schedule overrides

After closing, the job removes overrides dated more than `site:schedules.overrideRetentionDays` (default 90) days
before the closed day, from every schedule, and saves `site:schedules` if anything was removed.

- **Why the retention period:** reports read the site schedule's overrides for their period. Once an override is
  pruned, re-running a report for that period treats the day as a normal one, so its orders can land in
  `OutOfHours`. Keep the retention at least as long as you re-run old reports.
- **The closed day's own override is always kept,** even with a retention of zero, because rules on
  `business-day.closed` report on that day after the job runs.
- Pruning runs even when the day was already closed, so a failed prune is caught up next time. Nothing removed
  means nothing written.
- If `site:schedules` is locked, nothing is written and a warning is logged.
- Closing and pruning fail separately: each logs its own error and doesn't skip the other.

## Known issues

- **A failed close isn't retried.** A failure is logged and the job waits for its next fire, which closes only its
  own day. The missed day stays unclosed.
- **Nothing processes the event yet.** The outbox dispatcher isn't built, so no rule runs on
  `business-day.closed` (see [Event Bus](../../EventBus/README.md)).
- **Pruning can overwrite a concurrent schedule edit.** It reads, changes and writes the whole `site:schedules`
  value, so an edit saved between the read and the write is lost. Nothing else writes schedules yet. An admin UI
  should go through one schedule service that serializes writes.
