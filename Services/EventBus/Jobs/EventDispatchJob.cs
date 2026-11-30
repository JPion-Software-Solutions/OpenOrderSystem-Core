using OpenOrderSystem.Core.Services.EventBus.Dispatch.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Worker.Interfaces;
using OpenOrderSystem.Core.Services.QuartzScheduler.Jobs;
using Quartz;

namespace OpenOrderSystem.Core.Services.EventBus.Jobs;

/// <summary>
/// Runs the event dispatcher: turns events waiting in the outbox into queued rule actions.
/// </summary>
/// <remarks>
/// <para>
/// A system job, registered by the boot mode with a fallback trigger that fires every
/// <see cref="FallbackInterval"/>. It also runs whenever <see cref="IEventDispatchSignalService"/> fires it,
/// which the event bus does after every save that raised an event, so events are normally dispatched at
/// once and the timer only catches what a wake missed.
/// </para>
/// <para>
/// It lives in <see cref="PostBootTaskRunnerJob.Group"/>, apart from the <c>IOosJob</c> jobs, so rebuilding
/// their schedule never removes it. It never runs twice at once; a fire that arrives while it runs waits,
/// then finds little or nothing left to do.
/// </para>
/// </remarks>
[DisallowConcurrentExecution]
public sealed class EventDispatchJob : IJob
{
    /// <summary>
    /// How often the fallback trigger runs the dispatcher.
    /// </summary>
    public static readonly TimeSpan FallbackInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The key this job is registered under.
    /// </summary>
    public static readonly JobKey Key = new(nameof(EventDispatchJob), PostBootTaskRunnerJob.Group);

    private readonly IEventDispatchService _dispatcher;
    private readonly IEventDispatchSignalService _signal;
    private readonly IRuleActionWorkerSignalService _workerSignal;
    private readonly ILogger<EventDispatchJob> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="EventDispatchJob"/>.
    /// </summary>
    public EventDispatchJob(
        IEventDispatchService dispatcher,
        IEventDispatchSignalService signal,
        IRuleActionWorkerSignalService workerSignal,
        ILogger<EventDispatchJob> logger)
    {
        _dispatcher = dispatcher;
        _signal = signal;
        _workerSignal = workerSignal;
        _logger = logger;
    }

    /// <summary>
    /// Dispatches every waiting event, then wakes the rule action worker if any actions were queued.
    /// Failures are logged; the next run tries again.
    /// </summary>
    public async Task Execute(IJobExecutionContext context)
    {
        // Before reading the outbox, so an event saved from here on wakes the dispatcher again.
        _signal.DispatchStarted();

        try
        {
            var result = await _dispatcher.DispatchPendingAsync(context.CancellationToken);

            if (result.ActionsQueued > 0)
                _workerSignal.RequestRun();

            if (result.Failed > 0)
                _logger.LogWarning(
                    "Event dispatch: {Dispatched} event(s) dispatched, {Failed} failed, {Queued} action(s) queued.",
                    result.Dispatched, result.Failed, result.ActionsQueued);
            else if (!result.Idle)
                _logger.LogInformation(
                    "Event dispatch: {Dispatched} event(s) dispatched, {Queued} action(s) queued.",
                    result.Dispatched, result.ActionsQueued);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            // Shutting down; whatever is left is dispatched after the next start.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Event dispatch failed. It will be tried again on the next run.");
        }
    }
}
