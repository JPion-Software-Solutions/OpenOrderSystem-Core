using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.EventBus;
using OpenOrderSystem.Core.Rules;
using OpenOrderSystem.Core.Services.EventBus.Actions;
using OpenOrderSystem.Core.Services.EventBus.Actions.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Worker.Interfaces;

namespace OpenOrderSystem.Core.Services.EventBus.Worker;

/// <summary>
/// <see cref="IRuleActionWorkerService"/> that reads <see cref="QueuedRuleAction"/> rows from
/// <see cref="OosDbContext"/> and runs them through the keyed <see cref="IRuleActionHandler"/> for each
/// action key.
/// </summary>
/// <remarks>
/// <para>
/// Each action runs in a DI scope of its own, so handlers get fresh scoped services and one handler's
/// failure never leaves anything behind for another. Each result is saved on a context of its own.
/// </para>
/// <para>
/// A handler that ignores its cancellation token is still cut off at its timeout: the worker stops waiting
/// and records a timeout, but cannot stop the handler's code, which may keep running in the background
/// after its scope is disposed. Handlers should honor the token.
/// </para>
/// </remarks>
public sealed class DbRuleActionWorkerService : IRuleActionWorkerService
{
    /// <summary>
    /// How many actions are read from the queue at a time.
    /// </summary>
    internal const int BatchSize = 50;

    private readonly IDbContextFactory<OosDbContext> _contextFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IRuleActionCatalog _actions;
    private readonly ILogger<DbRuleActionWorkerService> _logger;
    private readonly TimeProvider _time;

    /// <summary>
    /// Initializes a new instance of <see cref="DbRuleActionWorkerService"/>.
    /// </summary>
    /// <param name="contextFactory">Creates the contexts the worker reads and writes through.</param>
    /// <param name="scopeFactory">Creates the DI scope each action's handler runs in.</param>
    /// <param name="actions">The rule action catalog, for each action's timeout.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="timeProvider">The clock; defaults to <see cref="TimeProvider.System"/>. Tests pass a fake one.</param>
    public DbRuleActionWorkerService(
        IDbContextFactory<OosDbContext> contextFactory,
        IServiceScopeFactory scopeFactory,
        IRuleActionCatalog actions,
        ILogger<DbRuleActionWorkerService> logger,
        TimeProvider? timeProvider = null)
    {
        _contextFactory = contextFactory;
        _scopeFactory = scopeFactory;
        _actions = actions;
        _logger = logger;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<RuleActionRunResult> RunPendingAsync(CancellationToken ct = default)
    {
        var tried = new HashSet<Guid>();
        int succeeded = 0, retrying = 0, failed = 0, cancelled = 0;

        while (!ct.IsCancellationRequested)
        {
            var now = _time.GetUtcNow();
            List<QueuedRuleAction> batch;
            await using (var db = await _contextFactory.CreateDbContextAsync(ct))
            {
                // Actions already run in this call are left out, so a cancelled one is not run over and over.
                batch = await db.QueuedRuleActions.AsNoTracking()
                    .Where(a => a.Status == QueuedRuleActionStatus.Pending
                        && (a.NextAttemptAt == null || a.NextAttemptAt <= now)
                        && !tried.Contains(a.Id))
                    .OrderBy(a => a.QueuedAt)
                    .ThenBy(a => a.Sequence)
                    .Take(BatchSize)
                    .ToListAsync(ct);
            }

            if (batch.Count == 0)
                break;

            foreach (var row in batch)
                tried.Add(row.Id);

            // Parallel.ForEachAsync takes items in order, so actions start in queue order.
            var options = new ParallelOptions { MaxDegreeOfParallelism = IRuleActionWorkerService.MaxConcurrency };
            await Parallel.ForEachAsync(batch, options, async (row, _) =>
            {
                switch (await RunOneAsync(row, ct))
                {
                    case Outcome.Succeeded: Interlocked.Increment(ref succeeded); break;
                    case Outcome.Retrying: Interlocked.Increment(ref retrying); break;
                    case Outcome.Failed: Interlocked.Increment(ref failed); break;
                    default: Interlocked.Increment(ref cancelled); break;
                }
            });
        }

        return new RuleActionRunResult(succeeded, retrying, failed, cancelled);
    }

    private enum Outcome
    {
        Succeeded,
        Retrying,
        Failed,
        Cancelled,
    }

    /// <summary>
    /// Runs one action and saves its result. Never throws.
    /// </summary>
    private async Task<Outcome> RunOneAsync(QueuedRuleAction row, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return Outcome.Cancelled;

        RuleActionResult result;
        if (!_actions.TryGet(row.ActionKey, out var descriptor))
        {
            result = RuleActionResult.Fail($"No rule action is registered for \"{row.ActionKey}\". It may have been removed since the action was queued.");
        }
        else if (!TryReadInput(row, out var input, out var inputError))
        {
            result = RuleActionResult.Fail(inputError);
        }
        else
        {
            var context = new RuleActionContext
            {
                ActionId = row.Id,
                Attempt = row.AttemptCount + 1,
                EventId = row.EventId,
                EventKey = row.EventKey,
                RuleId = row.RuleId,
                ActionKey = row.ActionKey,
                TargetDeviceId = row.TargetDeviceId,
                Input = input,
            };

            result = await InvokeAsync(context, descriptor.Timeout, ct);
        }

        return await RecordAsync(row, result, ct);
    }

    /// <summary>
    /// Resolves the handler in a scope of its own and runs it, turning every way it can end into a result.
    /// </summary>
    private async Task<RuleActionResult> InvokeAsync(RuleActionContext context, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutSource.CancelAfter(timeout);

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetKeyedService<IRuleActionHandler>(context.ActionKey);
            if (handler is null)
                return RuleActionResult.Fail($"No handler is registered for rule action \"{context.ActionKey}\".");

            // WaitAsync cuts off a handler that ignores its token; the token stops one that honors it.
            var result = await handler.InvokeAsync(context, timeoutSource.Token).WaitAsync(timeout, ct);

            if (result is null)
                return RuleActionResult.ExceptionThrown(new InvalidOperationException(
                    $"The handler for \"{context.ActionKey}\" returned no result."));

            // A handler that reports cancellation because its timeout fired has timed out, not been cancelled.
            if (result.Status == RuleActionStatus.Cancelled && !ct.IsCancellationRequested
                && timeoutSource.IsCancellationRequested)
                return RuleActionResult.TimedOut();

            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return RuleActionResult.Cancelled();
        }
        catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested)
        {
            return RuleActionResult.TimedOut();
        }
        catch (TimeoutException)
        {
            return RuleActionResult.TimedOut();
        }
        catch (Exception ex)
        {
            return RuleActionResult.ExceptionThrown(ex);
        }
    }

    /// <summary>
    /// Saves a result on the action's row, on a context of its own. Never throws.
    /// </summary>
    private async Task<Outcome> RecordAsync(QueuedRuleAction queued, RuleActionResult result, CancellationToken ct)
    {
        if (result.Status == RuleActionStatus.Cancelled)
            return Outcome.Cancelled;

        try
        {
            // Not the run's token: a finished run's result is saved even while shutting down, so the action
            // is not run again for nothing.
            await using var db = await _contextFactory.CreateDbContextAsync(CancellationToken.None);
            var row = await db.QueuedRuleActions.FirstOrDefaultAsync(a => a.Id == queued.Id, CancellationToken.None);
            if (row is null || row.Status != QueuedRuleActionStatus.Pending)
            {
                _logger.LogWarning(
                    "Rule action {ActionId} ({ActionKey}) was deleted or changed while it ran; its result ({Status}) was not saved.",
                    queued.Id, queued.ActionKey, result.Status);
                return Outcome.Cancelled;
            }

            var now = _time.GetUtcNow();
            row.AttemptCount++;
            row.NextAttemptAt = null;
            Outcome outcome;

            if (result.Status == RuleActionStatus.Success)
            {
                row.Status = QueuedRuleActionStatus.Succeeded;
                row.CompletedAt = now;
                row.JobId = result.JobId;
                row.LastError = null;
                row.ErrorType = null;
                outcome = Outcome.Succeeded;
            }
            else
            {
                row.LastError = result.ErrorMessage ?? result.Status.ToString();
                row.ErrorType = Truncate(result.ErrorType, QueuedRuleAction.ErrorTypeMaxLength);

                var retryable = result.Status is RuleActionStatus.RetryableFailure or RuleActionStatus.Timeout;
                if (retryable && row.AttemptCount < IRuleActionWorkerService.MaxAttempts)
                {
                    row.NextAttemptAt = now + IRuleActionWorkerService.RetryDelay;
                    outcome = Outcome.Retrying;
                }
                else
                {
                    row.Status = QueuedRuleActionStatus.Failed;
                    row.CompletedAt = now;
                    outcome = Outcome.Failed;
                }
            }

            await db.SaveChangesAsync(CancellationToken.None);
            Log(row, result, outcome);
            return outcome;
        }
        catch (Exception ex)
        {
            // The row stays as it was, so the action runs again on a later run: at least once.
            _logger.LogError(ex,
                "Saving the result ({Status}) of rule action {ActionId} ({ActionKey}) failed. It will run again.",
                result.Status, queued.Id, queued.ActionKey);
            return Outcome.Retrying;
        }
    }

    private void Log(QueuedRuleAction row, RuleActionResult result, Outcome outcome)
    {
        switch (outcome)
        {
            case Outcome.Succeeded:
                _logger.LogDebug("Rule action {ActionId} ({ActionKey}) succeeded on attempt {Attempt}.",
                    row.Id, row.ActionKey, row.AttemptCount);
                break;
            case Outcome.Retrying:
                _logger.LogWarning(result.Exception,
                    "Rule action {ActionId} ({ActionKey}) failed on attempt {Attempt} of {MaxAttempts} ({Status}) and will run again after {NextAttemptAt:O}. {Error}",
                    row.Id, row.ActionKey, row.AttemptCount, IRuleActionWorkerService.MaxAttempts, result.Status,
                    row.NextAttemptAt, row.LastError);
                break;
            default:
                _logger.LogError(result.Exception,
                    "Rule action {ActionId} ({ActionKey}) failed for good on attempt {Attempt} ({Status}) and was dead-lettered. {Error}",
                    row.Id, row.ActionKey, row.AttemptCount, result.Status, row.LastError);
                break;
        }
    }

    /// <summary>
    /// Reads a row's input as a JSON object that does not depend on a disposed document.
    /// </summary>
    private static bool TryReadInput(QueuedRuleAction row, out JsonElement input, out string error)
    {
        input = default;
        try
        {
            using var document = JsonDocument.Parse(row.Input);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = $"The action's input must be a JSON object, but was {RuleJson.Describe(document.RootElement.ValueKind)}.";
                return false;
            }

            input = document.RootElement.Clone();
            error = string.Empty;
            return true;
        }
        catch (JsonException ex)
        {
            error = $"The action's input is not valid JSON: {ex.Message}";
            return false;
        }
    }

    private static string? Truncate(string? value, int max) =>
        value is { Length: > 0 } && value.Length > max ? value[..max] : value;
}
