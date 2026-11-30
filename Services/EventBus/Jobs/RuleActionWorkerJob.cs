using OpenOrderSystem.Core.Services.EventBus.Worker.Interfaces;
using OpenOrderSystem.Core.Services.QuartzScheduler.Jobs;
using Quartz;

namespace OpenOrderSystem.Core.Services.EventBus.Jobs;

/// <summary>
/// Runs the rule action worker: runs queued rule actions through their handlers.
/// </summary>
/// <remarks>
/// <para>
/// A system job, registered by the boot mode with a fallback trigger that fires every
/// <see cref="FallbackInterval"/>. It also runs whenever <see cref="IRuleActionWorkerSignalService"/> fires
/// it, which <see cref="EventDispatchJob"/> does after queuing actions, so new actions run at once. The timer
/// runs retries once their wait has passed, and anything a wake missed.
/// </para>
/// <para>
/// It lives in <see cref="PostBootTaskRunnerJob.Group"/>, apart from the <c>IOosJob</c> jobs, so rebuilding
/// their schedule never removes it. It never runs twice at once.
/// </para>
/// </remarks>
[DisallowConcurrentExecution]
public sealed class RuleActionWorkerJob : IJob
{
    /// <summary>
    /// How often the fallback trigger runs the worker.
    /// </summary>
    public static readonly TimeSpan FallbackInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The key this job is registered under.
    /// </summary>
    public static readonly JobKey Key = new(nameof(RuleActionWorkerJob), PostBootTaskRunnerJob.Group);

    private readonly IRuleActionWorkerService _worker;
    private readonly IRuleActionWorkerSignalService _signal;
    private readonly ILogger<RuleActionWorkerJob> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="RuleActionWorkerJob"/>.
    /// </summary>
    public RuleActionWorkerJob(
        IRuleActionWorkerService worker,
        IRuleActionWorkerSignalService signal,
        ILogger<RuleActionWorkerJob> logger)
    {
        _worker = worker;
        _signal = signal;
        _logger = logger;
    }

    /// <summary>
    /// Runs every pending action that is due. Failures are logged; the next run tries again.
    /// </summary>
    public async Task Execute(IJobExecutionContext context)
    {
        // Before reading the queue, so an action queued from here on wakes the worker again.
        _signal.RunStarted();

        try
        {
            var result = await _worker.RunPendingAsync(context.CancellationToken);

            if (result.Retrying > 0 || result.Failed > 0)
                _logger.LogWarning(
                    "Rule actions: {Succeeded} succeeded, {Retrying} will retry, {Failed} dead-lettered, {Cancelled} cancelled.",
                    result.Succeeded, result.Retrying, result.Failed, result.Cancelled);
            else if (!result.Idle)
                _logger.LogInformation(
                    "Rule actions: {Succeeded} succeeded, {Cancelled} cancelled.",
                    result.Succeeded, result.Cancelled);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            // Shutting down; pending actions run after the next start.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The rule action worker failed. It will try again on the next run.");
        }
    }
}
