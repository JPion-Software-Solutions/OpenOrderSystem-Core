using OpenOrderSystem.Core.Services.EventBus.Dispatch.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Jobs;
using Quartz;

namespace OpenOrderSystem.Core.Services.EventBus.Dispatch;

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
    private readonly QuartzJobWake _wake;

    /// <summary>
    /// Initializes a new instance of <see cref="QuartzEventDispatchSignalService"/>.
    /// </summary>
    public QuartzEventDispatchSignalService(
        ISchedulerFactory schedulerFactory,
        ILogger<QuartzEventDispatchSignalService> logger)
    {
        _wake = new QuartzJobWake(schedulerFactory, EventDispatchJob.Key, logger, "event dispatcher");
    }

    /// <inheritdoc />
    public void RequestDispatch() => _wake.Request();

    /// <inheritdoc />
    public void DispatchStarted() => _wake.Started();
}
