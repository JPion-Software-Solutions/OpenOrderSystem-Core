using OpenOrderSystem.Core.Services.EventBus.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Jobs;
using Quartz;

namespace OpenOrderSystem.Core.Services.EventBus;

/// <summary>
/// <see cref="IEventDispatchSignalService"/> that fires <see cref="EventDispatchJob"/> through Quartz.
/// </summary>
/// <remarks>
/// <para>
/// A singleton: it holds the flag that combines requests made before the job starts. Once a request has
/// fired the job, further requests do nothing until the job calls <see cref="DispatchStarted"/>. The job
/// reads the outbox after that, so it sees every event saved before any request it swallowed.
/// </para>
/// <para>
/// If firing the job fails, for example because <see cref="EventDispatchJob"/> was never added to the
/// scheduler, the failure is logged and the flag cleared. The fallback timer still dispatches the events.
/// </para>
/// </remarks>
public sealed class QuartzEventDispatchSignalService : IEventDispatchSignalService
{
    private readonly ISchedulerFactory _schedulerFactory;
    private readonly ILogger<QuartzEventDispatchSignalService> _logger;
    private int _requested;

    /// <summary>
    /// Initializes a new instance of <see cref="QuartzEventDispatchSignalService"/>.
    /// </summary>
    public QuartzEventDispatchSignalService(
        ISchedulerFactory schedulerFactory,
        ILogger<QuartzEventDispatchSignalService> logger)
    {
        _schedulerFactory = schedulerFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public void RequestDispatch()
    {
        if (Interlocked.Exchange(ref _requested, 1) == 1)
            return;

        _ = FireAsync();
    }

    /// <inheritdoc />
    public void DispatchStarted() => Volatile.Write(ref _requested, 0);

    private async Task FireAsync()
    {
        try
        {
            var scheduler = await _schedulerFactory.GetScheduler();
            await scheduler.TriggerJob(EventDispatchJob.Key);
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _requested, 0);
            _logger.LogWarning(ex,
                "Could not wake the event dispatcher. Waiting events will be dispatched on its next timed run.");
        }
    }
}
