using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Retention.Interfaces;
using OpenOrderSystem.Core.Services.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;
using OpenOrderSystem.Core.Services.QuartzScheduler.Interfaces;
using Quartz;

namespace OpenOrderSystem.Core.Services.EventBus.Jobs;

/// <summary>
/// Deletes finished event bus records past their retention period, once a day at the site's end of day.
/// </summary>
/// <remarks>
/// <para>
/// Runs at <see cref="OrderingConfigKeys.EndOfDay"/> in the site's time zone, the same time as the end-of-day job:
/// end of day is the point at which daily work happens, and the operator chooses it to suit the site's hours.
/// </para>
/// <para>
/// The retention periods (<see cref="EventBusConfigKeys.RetentionDays"/> and
/// <see cref="EventBusConfigKeys.DeadLetterRetentionDays"/>) are read on every run, so a change takes effect at the
/// next end of day without rebuilding the schedule. See <see cref="IEventBusRetentionService"/> for what is deleted.
/// </para>
/// </remarks>
[DisallowConcurrentExecution]
public sealed class EventBusRetentionJob : IOosJob
{
    private readonly IEventBusRetentionService _retention;
    private readonly IConfigurationStore _config;
    private readonly ILogger<EventBusRetentionJob> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="EventBusRetentionJob"/>.
    /// </summary>
    public EventBusRetentionJob(
        IEventBusRetentionService retention,
        IConfigurationStore config,
        ILogger<EventBusRetentionJob> logger)
    {
        _retention = retention;
        _config = config;
        _logger = logger;
    }

    /// <summary>
    /// Reads the retention periods and prunes. Failures are logged; the next end of day tries again.
    /// </summary>
    public async Task Execute(IJobExecutionContext context)
    {
        try
        {
            var retention = EventBusRetention.FromDays(
                await _config.GetConfigurationAsync(EventBusConfigKeys.RetentionDays, EventBusConfigKeys.DefaultRetentionDays),
                await _config.GetConfigurationAsync(EventBusConfigKeys.DeadLetterRetentionDays, EventBusConfigKeys.DefaultDeadLetterRetentionDays));

            var result = await _retention.PruneAsync(retention, context.CancellationToken);

            _logger.LogInformation(
                "Event bus retention: deleted {Events} processed event(s), {Succeeded} succeeded action(s) and {DeadLettered} dead-lettered action(s). Keeping finished records {Finished}, dead letters {DeadLetter}.",
                result.Events, result.SucceededActions, result.DeadLetteredActions,
                Describe(retention.Finished), Describe(retention.DeadLetter));
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            // Shutting down; the rest is pruned at the next end of day.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Event bus retention failed. It will try again at the next end of day.");
        }
    }

    private static string Describe(TimeSpan? period) => period is { } p ? $"{p.TotalDays:0} days" : "forever";

    /// <summary>
    /// Schedules the job daily at the site's end of day, in the site's time zone.
    /// </summary>
    /// <remarks>
    /// The end of day and time zone are read here, so a change to either takes effect on the next schedule rebuild,
    /// as for the end-of-day job. When a run is missed, for example because the app was down, it runs once as soon
    /// as it can and then returns to its schedule.
    /// </remarks>
    /// <inheritdoc cref="IOosJob.RegisterAsync"/>
    public static async Task RegisterAsync(IServiceProvider services, IScheduler scheduler, CancellationToken cancellationToken)
    {
        var config = services.GetRequiredService<IConfigurationStore>();
        var time = services.GetRequiredService<ITimeNormalizationService>();

        var endOfDay = await config.GetConfigurationAsync(OrderingConfigKeys.EndOfDay, OrderingConfigKeys.DefaultEndOfDay);
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(await time.GetLocalTimezoneId());

        var job = JobBuilder.Create<EventBusRetentionJob>()
            .WithIdentity(nameof(EventBusRetentionJob), IOosJob.Group)
            .Build();

        var trigger = TriggerBuilder.Create()
            .WithIdentity($"{nameof(EventBusRetentionJob)}-trigger", IOosJob.Group)
            .WithSchedule(CronScheduleBuilder
                .DailyAtHourAndMinute(endOfDay.Hour, endOfDay.Minute)
                .InTimeZone(timeZone)
                .WithMisfireHandlingInstructionFireAndProceed())
            .Build();

        await scheduler.ScheduleJob(job, trigger, cancellationToken);
    }
}
