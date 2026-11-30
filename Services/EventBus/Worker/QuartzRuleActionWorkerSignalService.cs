using OpenOrderSystem.Core.Services.EventBus.Dispatch;
using OpenOrderSystem.Core.Services.EventBus.Jobs;
using OpenOrderSystem.Core.Services.EventBus.Worker.Interfaces;
using Quartz;

namespace OpenOrderSystem.Core.Services.EventBus.Worker;

/// <summary>
/// <see cref="IRuleActionWorkerSignalService"/> that fires <see cref="RuleActionWorkerJob"/> through Quartz.
/// </summary>
/// <remarks>
/// A singleton: it holds the flag that combines requests made before the job starts, the same way as
/// <see cref="QuartzEventDispatchSignalService"/>.
/// </remarks>
public sealed class QuartzRuleActionWorkerSignalService : IRuleActionWorkerSignalService
{
    private readonly QuartzJobWake _wake;

    /// <summary>
    /// Initializes a new instance of <see cref="QuartzRuleActionWorkerSignalService"/>.
    /// </summary>
    public QuartzRuleActionWorkerSignalService(
        ISchedulerFactory schedulerFactory,
        ILogger<QuartzRuleActionWorkerSignalService> logger)
    {
        _wake = new QuartzJobWake(schedulerFactory, RuleActionWorkerJob.Key, logger, "rule action worker");
    }

    /// <inheritdoc />
    public void RequestRun() => _wake.Request();

    /// <inheritdoc />
    public void RunStarted() => _wake.Started();
}
