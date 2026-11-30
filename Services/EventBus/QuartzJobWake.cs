using Quartz;

namespace OpenOrderSystem.Core.Services.EventBus;

/// <summary>
/// Fires one Quartz job on request, combining requests made before the job starts into one fire.
/// </summary>
/// <remarks>
/// <para>
/// Once a request has fired the job, further requests do nothing until the job calls
/// <see cref="Started"/>. The job reads its work after that, so it sees everything that existed before any
/// request it swallowed.
/// </para>
/// <para>
/// If firing fails, for example because the job was never added to the scheduler, the failure is logged
/// and the flag cleared. The job's fallback trigger still picks the work up.
/// </para>
/// </remarks>
internal sealed class QuartzJobWake(ISchedulerFactory schedulerFactory, JobKey job, ILogger logger, string what)
{
    private int _requested;

    /// <summary>Asks the job to run as soon as it can. Returns at once and never throws.</summary>
    public void Request()
    {
        if (Interlocked.Exchange(ref _requested, 1) == 1)
            return;

        _ = FireAsync();
    }

    /// <summary>Called by the job as it starts, before it reads its work.</summary>
    public void Started() => Volatile.Write(ref _requested, 0);

    private async Task FireAsync()
    {
        try
        {
            var scheduler = await schedulerFactory.GetScheduler();
            await scheduler.TriggerJob(job);
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _requested, 0);
            logger.LogWarning(ex, "Could not wake the {What}. Waiting work will be picked up on its next timed run.", what);
        }
    }
}
