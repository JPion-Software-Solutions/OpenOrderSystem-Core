using System.Collections.Concurrent;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Catalog.Interfaces;
using OpenOrderSystem.Core.Services.QuartzScheduler.Interfaces;
using Quartz;

namespace OpenOrderSystem.Core.Services.Catalog.Jobs;

/// <summary>
/// Applies stored catalog batches when they start and undoes them when they end, on every minute.
/// </summary>
/// <remarks>
/// <para>
/// What is due is read from the database on every run, so nothing is lost when the app is down or the schedule is
/// rebuilt. Whatever was missed runs in the order it was meant to happen.
/// </para>
/// <para>Always enabled. Runs never overlap.</para>
/// </remarks>
[DisallowConcurrentExecution]
public sealed class CatalogBatchJob : IOosJob
{
    /// <summary>
    /// How many times in a row a batch can hit a database error before the ones after it stop waiting for it.
    /// </summary>
    public const int MaxBlockingFailures = 5;

    /// <summary>Database errors in a row, by batch. Static because Quartz creates a new job instance for each run.</summary>
    private static readonly ConcurrentDictionary<Guid, int> Failures = new();

    private readonly ICatalogBatchStore _batches;
    private readonly ILogger<CatalogBatchJob> _logger;

    /// <summary>Initializes a new instance of <see cref="CatalogBatchJob"/>. Quartz creates one for each run.</summary>
    public CatalogBatchJob(ICatalogBatchStore batches, ILogger<CatalogBatchJob> logger)
    {
        _batches = batches;
        _logger = logger;
    }

    /// <summary>Runs everything that is due. Failures are logged, and the next run tries again.</summary>
    public async Task Execute(IJobExecutionContext context)
    {
        try { await RunDueAsync(context.CancellationToken); }
        catch (Exception ex) { _logger.LogError(ex, "Running due catalog batches failed. It will try again in a minute."); }
    }

    /// <summary>Applies and ends every batch that is due, oldest first.</summary>
    public async Task RunDueAsync(CancellationToken cancellationToken = default)
    {
        foreach (var due in await _batches.GetDueBatches())
        {
            // A batch is all or nothing, so stop between them, never during one.
            if (cancellationToken.IsCancellationRequested) return;

            var result = due.Ending ? await _batches.EndStoredBatch(due.Id) : await _batches.ApplyStoredBatch(due.Id);
            var action = due.Ending ? "ended" : "applied";
            if (result.Status == CatalogResultStatus.StorageError)
            {
                var failures = Failures.AddOrUpdate(due.Id, 1, (_, count) => count + 1);
                _logger.LogError("Catalog batch '{Name}' ({Id}) couldn't be {Action}, attempt {Attempt}: {Message}", due.Name, due.Id, action, failures, result.Message);
                // A later batch may only match once this one is done, and one that doesn't match fails for good. So they
                // wait, but not forever.
                if (failures < MaxBlockingFailures) return;
                continue;
            }

            Failures.TryRemove(due.Id, out _);
            if (!result.IsSuccess)
                _logger.LogWarning("Catalog batch '{Name}' ({Id}) couldn't be {Action}: {Message} {Problems}", due.Name, due.Id, action, result.Message,
                    string.Join("; ", result.Problems.Select(p => $"{p.Path}: {p.Message}")));
            else if (result.Skipped.Count > 0)
                _logger.LogWarning("Catalog batch '{Name}' ({Id}) ended, changes undone except: {Skipped}", due.Name, due.Id,
                    string.Join("; ", result.Skipped.Select(p => $"{p.Path}: {p.Message}")));
            else if (due.Ending)
                _logger.LogInformation("Catalog batch '{Name}' ({Id}) ended, changes undone.", due.Name, due.Id);
            else if (due.EndUtc is { } end)
                _logger.LogInformation("Catalog batch '{Name}' ({Id}) applied, ends {EndUtc:yyyy-MM-dd HH:mm} UTC.", due.Name, due.Id, end);
            else
                _logger.LogInformation("Catalog batch '{Name}' ({Id}) applied.", due.Name, due.Id);
        }
    }

    /// <summary>Schedules the job at the start of every minute, so a batch set for midnight starts at midnight.</summary>
    /// <inheritdoc cref="IOosJob.RegisterAsync"/>
    public static async Task RegisterAsync(IServiceProvider services, IScheduler scheduler, CancellationToken cancellationToken)
    {
        var job = JobBuilder.Create<CatalogBatchJob>()
            .WithIdentity(nameof(CatalogBatchJob), IOosJob.Group)
            .Build();

        // A run that was missed doesn't need making up for: the next one finds the same batches.
        var trigger = TriggerBuilder.Create()
            .WithIdentity($"{nameof(CatalogBatchJob)}-trigger", IOosJob.Group)
            .WithSchedule(CronScheduleBuilder.CronSchedule("0 * * * * ?").WithMisfireHandlingInstructionDoNothing())
            .Build();

        await scheduler.ScheduleJob(job, trigger, cancellationToken);
    }
}
