# Running actions

The action worker runs queued rule actions through their handlers. Source:
`Services/EventBus/Worker/DbRuleActionWorkerService.cs` (`IRuleActionWorkerService`) and
`Services/EventBus/Jobs/RuleActionWorkerJob.cs`.

## When it runs

`RuleActionWorkerJob` is a Quartz **system** job, added by the boot mode next to `EventDispatchJob`. It never runs
twice at once.

| Trigger | When |
|---|---|
| **Wake** | After a dispatcher run that queued actions (`IRuleActionWorkerSignalService.RequestRun`). Requests are combined the same way as the dispatcher's |
| **Fallback** | Every 15 seconds (`RuleActionWorkerJob.FallbackInterval`). Runs retries once their wait has passed, and anything a wake missed |

## What one run does

1. Reads `Pending` actions that are due (`NextAttemptAt` is null or has passed), in `QueuedAt`, then `Sequence`
   order, 50 at a time, until none are left.
2. Runs up to **4 at once** (`IRuleActionWorkerService.MaxConcurrency`). They start in queue order but can finish in
   any order, so never rely on one action finishing before another.
3. For each action:
   - resolves the keyed `IRuleActionHandler` for its `ActionKey`, in a **DI scope of its own**
   - builds the `RuleActionContext`: `Attempt` is `AttemptCount + 1`, `Input` is the row's `{ event, settings }`
   - runs the handler, cut off after the action's timeout
   - saves the result on the row, on a context of its own
4. Runs each action at most once per run.

## Results

| Handler result | Row afterwards |
|---|---|
| `Ok(jobId)` | `Succeeded`, `CompletedAt` set, `JobId` saved, errors cleared |
| `Retry(message)`, an exception, or a timeout | Still `Pending`, `NextAttemptAt` = now + 30 s. On the 5th attempt it's `Failed` instead |
| `Fail(message)` | `Failed` at once |
| `Cancelled()`, or the run was cancelled (shutdown) | Unchanged. The attempt isn't counted |

- `Failed` is the dead-letter state: the action never runs again on its own. Set it back to `Pending` to retry it.
- `LastError` holds the message and `ErrorType` the exception's full type name. The exception itself is only logged.
- An action whose key has no handler any more, or whose `Input` isn't a JSON object, is `Failed` without running.
- If saving a result fails, the row is left as it was and the action runs again later. That's what at-least-once
  means in practice.

## Writing a handler

- **Be idempotent on `context.ActionId`.** An action can run more than once: a retry, or a run whose result
  couldn't be saved. Pass `ActionId` as the device job's `SourceActionId`, or as a dedupe key to an outside provider.
- **Pick the right result.** Return `Fail` for what retrying can't fix (bad settings, a missing target) and `Retry`
  for transient problems. An unexpected exception is treated as retryable.
- **Honor the cancellation token.** It fires on shutdown and at the timeout. A handler that ignores it is still cut
  off at the timeout, but its code keeps running in the background after its scope is disposed.
- **Timeout:** 30 seconds by default. Set `[RuleAction(..., TimeoutSeconds = n)]` for an action that needs more or
  should give up sooner. A negative value fails startup.
