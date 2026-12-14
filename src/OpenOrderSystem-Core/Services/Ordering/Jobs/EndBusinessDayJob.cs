using System.Globalization;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Events.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Events;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;
using OpenOrderSystem.Core.Services.QuartzScheduler.Interfaces;
using OpenOrderSystem.Core.Services.UI.Terminal;
using Quartz;

namespace OpenOrderSystem.Core.Services.Ordering.Jobs;

/// <summary>
/// Closes the business day: raises <see cref="BusinessDayClosed"/> once a day, at the configured end of day.
/// </summary>
/// <remarks>
/// <para>
/// Always enabled. It is not listed in the schedule manifest. It fires daily at
/// <see cref="OrderingConfigKeys.EndOfDay"/>, to the minute, in the site's local time zone.
/// </para>
/// <para>
/// The event is raised with <see cref="ISystemEventBus.RaiseOnceAsync{TEvent}"/>, keyed by the business date, so a
/// day is closed at most once however many times the job fires for it. What happens on close, such as reports, is
/// up to the event's rules.
/// </para>
/// <para>
/// It also prunes old schedule overrides and unused unenrolled terminal configs. See <see cref="Execute"/>.
/// </para>
/// </remarks>
[DisallowConcurrentExecution]
public class EndBusinessDayJob : IOosJob
{
    private readonly ISystemEventBus _events;
    private readonly OosDbContext _db;
    private readonly IConfigurationStore _config;
    private readonly ITimeNormalizationService _time;
    private readonly UnenrolledTerminalConfigStore _unenrolledTerminals;
    private readonly ILogger<EndBusinessDayJob> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="EndBusinessDayJob"/>. Quartz creates one for each run, in its own scope.
    /// </summary>
    /// <param name="events">The event bus.</param>
    /// <param name="db">This run's database context, which the event is saved through.</param>
    /// <param name="config">The config store, for the end of day and the schedules.</param>
    /// <param name="time">The site's local time zone.</param>
    /// <param name="unenrolledTerminals">Unenrolled terminal configs, pruned after closing.</param>
    /// <param name="logger">The logger.</param>
    public EndBusinessDayJob(
        ISystemEventBus events,
        OosDbContext db,
        IConfigurationStore config,
        ITimeNormalizationService time,
        UnenrolledTerminalConfigStore unenrolledTerminals,
        ILogger<EndBusinessDayJob> logger)
    {
        _events = events;
        _db = db;
        _config = config;
        _time = time;
        _unenrolledTerminals = unenrolledTerminals;
        _logger = logger;
    }

    /// <summary>
    /// Raises <see cref="BusinessDayClosed"/> for the business day that ended at this run's scheduled fire time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The closed day is the business day 1 ms before the scheduled fire time, not the current time. That stays
    /// correct when a missed run is caught up late, and when daylight saving skips the end-of-day time and Quartz
    /// fires after the gap, because 1 ms before that is still before the gap.
    /// </para>
    /// <para>
    /// After closing, it prunes schedule overrides older than
    /// <see cref="OrderingConfigKeys.OverrideRetentionDays"/> days before the closed day. The closed day's own
    /// override is always kept, because reports on it read it. Pruning runs even when the day was already closed,
    /// and removing nothing writes nothing.
    /// </para>
    /// <para>
    /// Last, it deletes unenrolled terminal configs not used for <see cref="UnenrolledTerminalConfigStore.RetentionDays"/> days.
    /// </para>
    /// <para>
    /// Closing and each pruning step log their own failure instead of throwing, so one failing doesn't skip the others.
    /// Quartz doesn't retry the run, so a failed close is missed until the job next fires, which closes only its
    /// own day. A failed prune is caught up by the next run.
    /// </para>
    /// </remarks>
    /// <param name="context">The Quartz execution context.</param>
    public async Task Execute(IJobExecutionContext context)
    {
        DateOnly closed;
        try
        {
            var settings = await OrderingSettings.LoadAsync(_config, _time);
            var firedAt = context.ScheduledFireTimeUtc ?? context.FireTimeUtc;
            closed = settings.BusinessDayOf(firedAt - TimeSpan.FromMilliseconds(1));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Closing the business day failed: the ordering settings couldn't be read.");
            return;
        }

        var dedupeKey = closed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        try
        {
            var result = await _events.RaiseOnceAsync(_db, new BusinessDayClosed(closed), dedupeKey, context.CancellationToken);
            if (result.Raised)
            {
                await _db.SaveChangesAsync(context.CancellationToken);
                _logger.LogInformation("Closed business day {BusinessDate}.", dedupeKey);
            }
            else
            {
                _logger.LogInformation("Business day {BusinessDate} was already closed.", dedupeKey);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Closing business day {BusinessDate} failed.", dedupeKey);
        }

        try
        {
            await PruneOverridesAsync(closed);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pruning schedule overrides after closing {BusinessDate} failed.", dedupeKey);
        }

        try
        {
            await _unenrolledTerminals.PruneAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pruning unenrolled terminal configs after closing {BusinessDate} failed.", dedupeKey);
        }
    }

    /// <summary>
    /// Removes schedule overrides dated more than the retention period before <paramref name="closed"/>, and saves the
    /// schedules if any were removed.
    /// </summary>
    private async Task PruneOverridesAsync(DateOnly closed)
    {
        var retention = Math.Max(0, await _config.GetConfigurationAsync(
            OrderingConfigKeys.OverrideRetentionDays, OrderingConfigKeys.DefaultOverrideRetentionDays));
        var schedules = await _config.GetConfigurationAsync<ScheduleSet>(OrderingConfigKeys.Schedules);
        if (schedules is null)
            return;

        var cutoff = closed.AddDays(-retention);
        var removed = schedules.PruneOverrides(cutoff);
        if (removed == 0)
            return;

        if (await _config.SetConfigurationAsync(OrderingConfigKeys.Schedules, schedules) is null)
        {
            _logger.LogWarning("{Count} schedule overrides before {Cutoff} are due for pruning, but {Key} is locked.",
                removed, cutoff, OrderingConfigKeys.Schedules);
            return;
        }

        _logger.LogInformation("Pruned {Count} schedule overrides dated before {Cutoff}.", removed, cutoff);
    }

    /// <summary>
    /// Schedules the job daily at the configured end of day in the site's local time zone.
    /// </summary>
    /// <remarks>
    /// The end of day and time zone are read once, here, so a change to either takes effect on the next schedule
    /// rebuild. Seconds in the end of day are ignored. When a run is missed, for example because the app was down,
    /// it runs once as soon as it can and then returns to its schedule.
    /// </remarks>
    /// <inheritdoc cref="IOosJob.RegisterAsync"/>
    public static async Task RegisterAsync(IServiceProvider services, IScheduler scheduler, CancellationToken cancellationToken)
    {
        var config = services.GetRequiredService<IConfigurationStore>();
        var time = services.GetRequiredService<ITimeNormalizationService>();

        var endOfDay = await config.GetConfigurationAsync(OrderingConfigKeys.EndOfDay, OrderingConfigKeys.DefaultEndOfDay);
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(await time.GetLocalTimezoneId());

        var job = JobBuilder.Create<EndBusinessDayJob>()
            .WithIdentity(nameof(EndBusinessDayJob), IOosJob.Group)
            .Build();

        var trigger = TriggerBuilder.Create()
            .WithIdentity($"{nameof(EndBusinessDayJob)}-trigger", IOosJob.Group)
            .WithSchedule(CronScheduleBuilder
                .DailyAtHourAndMinute(endOfDay.Hour, endOfDay.Minute)
                .InTimeZone(timeZone) // Without this, it fires at end of day in the server's time zone.
                .WithMisfireHandlingInstructionFireAndProceed())
            .Build();

        await scheduler.ScheduleJob(job, trigger, cancellationToken);
    }
}
