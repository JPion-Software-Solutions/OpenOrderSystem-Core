using System.Collections.Specialized;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Catalog.Interfaces;
using OpenOrderSystem.Core.Services.Catalog.Jobs;
using OpenOrderSystem.Core.Services.QuartzScheduler.Interfaces;
using Quartz;
using Quartz.Impl;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>Starting and ending stored batches on time.</summary>
public sealed class CatalogBatchJobTests : CatalogTestBase
{
    // One time for the whole test, so times the same number of hours away are really the same.
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

    private Guid _variant;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _variant = (await Add(NewProduct("Pizza", NewVariant("Large", 10m)))).Variants!.Single().Id!.Value;
    }

    private Task Run() => new CatalogBatchJob(Catalog, NullLogger<CatalogBatchJob>.Instance).RunDueAsync();

    /// <summary>Stores a price change, then moves its times to hours from now, which may be in the past.</summary>
    private async Task<Guid> Store(decimal previous, decimal value, double start, double? end = null)
    {
        var json = FormattableString.Invariant(
            $"{{'version':1,'update':[{{'type':'variant','id':'{_variant}','values':{{'Price':{{'previous':{previous},'new':{value}}}}}}}]}}").Replace('\'', '"');
        Assert.True(CatalogBatchJson.TryRead(json, out var batch, out _));
        var id = Ok(await Catalog.ScheduleBatch(new("Sale", batch, DateTimeOffset.UtcNow, "user-1"))).StoredId!.Value;
        await Move(id, start, end);
        return id;
    }

    private async Task Move(Guid id, double start, double? end)
    {
        DateTimeOffset? endUtc = end is { } hours ? _now.AddHours(hours) : null;
        await using var db = Db();
        await db.CatalogBatches.Where(b => b.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.StartUtc, _now.AddHours(start)).SetProperty(b => b.EndUtc, endUtc));
    }

    private async Task<(CatalogBatchStatus, decimal)> State(Guid id)
    {
        await using var db = Db();
        return ((await db.CatalogBatches.SingleAsync(b => b.Id == id)).Status, (await db.Variants.SingleAsync()).Price);
    }

    [Fact]
    public async Task A_batch_starts_and_ends_when_its_time_comes()
    {
        var id = await Store(10, 8, start: 1, end: 2);
        await Run();
        Assert.Equal((CatalogBatchStatus.Scheduled, 10m), await State(id));

        await Move(id, -1, 1);
        await Run();
        Assert.Equal((CatalogBatchStatus.Applied, 8m), await State(id));
        await Run();
        Assert.Equal((CatalogBatchStatus.Applied, 8m), await State(id));

        await Move(id, -2, -1);
        await Run();
        Assert.Equal((CatalogBatchStatus.Ended, 10m), await State(id));
        Assert.Empty(await Catalog.GetDueBatches());
    }

    [Fact]
    public async Task The_log_says_whether_a_batch_is_going_to_end()
    {
        var log = new ListLogger();
        var job = new CatalogBatchJob(Catalog, log);
        var sale = await Store(10, 8, start: -2, end: 1);
        await job.RunDueAsync();
        await Move(sale, -2, -1);
        await job.RunDueAsync();
        var change = await Store(10, 12, start: -1);
        await job.RunDueAsync();

        Assert.Equal(
        [
            $"Catalog batch 'Sale' ({sale}) applied, ends {_now.AddHours(1):yyyy-MM-dd HH:mm} UTC.",
            $"Catalog batch 'Sale' ({sale}) ended, changes undone.",
            $"Catalog batch 'Sale' ({change}) applied."
        ], log.Messages);
    }

    [Fact]
    public async Task A_batch_without_an_end_stays_applied()
    {
        var id = await Store(10, 12, start: -5);
        await Run();
        await Run();
        Assert.Equal((CatalogBatchStatus.Applied, 12m), await State(id));
    }

    [Fact]
    public async Task A_sale_that_was_over_before_it_started_is_skipped()
    {
        var id = await Store(10, 8, start: -3, end: -1);
        await Run();
        Assert.Equal((CatalogBatchStatus.Missed, 10m), await State(id));
        Assert.Empty(await Catalog.GetDueBatches());
    }

    [Fact]
    public async Task Overdue_batches_run_in_the_order_they_were_meant_to_happen()
    {
        // Each one only matches if the ones before it have run. They are stored in another order on purpose.
        var last = await Store(12, 14, start: -1);
        var second = await Store(10, 12, start: -2);
        var first = await Store(10, 8, start: -4, end: 1);
        Ok(await Catalog.ApplyStoredBatch(first));
        await Move(first, -4, -2); // ends as the second one starts

        await Run();
        Assert.Equal((CatalogBatchStatus.Ended, 14m), await State(first));
        Assert.Equal(CatalogBatchStatus.Applied, (await State(second)).Item1);
        Assert.Equal(CatalogBatchStatus.Applied, (await State(last)).Item1);
    }

    [Fact]
    public async Task A_batch_that_doesnt_match_fails_without_stopping_the_next()
    {
        var bad = await Store(99, 1, start: -2);
        var good = await Store(10, 8, start: -1);
        await Run();
        Assert.Equal((CatalogBatchStatus.Failed, 8m), await State(bad));
        Assert.Equal(CatalogBatchStatus.Applied, (await State(good)).Item1);
    }

    [Fact]
    public async Task Later_batches_wait_for_one_with_a_database_error_but_not_forever()
    {
        var store = new BrokenStore();
        var job = new CatalogBatchJob(store, NullLogger<CatalogBatchJob>.Instance);
        for (var run = 1; run < CatalogBatchJob.MaxBlockingFailures; run++) await job.RunDueAsync();
        Assert.All(store.Tried, id => Assert.Equal(store.Broken, id));
        Assert.Equal(CatalogBatchJob.MaxBlockingFailures - 1, store.Tried.Count);

        await job.RunDueAsync();
        Assert.Equal([store.Broken, store.Next], store.Tried.TakeLast(2));
    }

    [Fact]
    public async Task It_is_scheduled_on_every_minute()
    {
        var scheduler = await new StdSchedulerFactory(new NameValueCollection { ["quartz.scheduler.instanceName"] = Guid.NewGuid().ToString() }).GetScheduler();
        try
        {
            await CatalogBatchJob.RegisterAsync(null!, scheduler, CancellationToken.None);
            var trigger = Assert.Single(await scheduler.GetTriggersOfJob(new JobKey(nameof(CatalogBatchJob), IOosJob.Group)));
            var next = trigger.GetFireTimeAfter(new DateTimeOffset(2099, 1, 3, 23, 59, 30, TimeSpan.Zero));
            Assert.Equal(new DateTimeOffset(2099, 1, 4, 0, 0, 0, TimeSpan.Zero), next);
        }
        finally { await scheduler.Shutdown(); }
    }

    private sealed class ListLogger : ILogger<CatalogBatchJob>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    /// <summary>Two due batches, the first of which always hits a database error.</summary>
    private sealed class BrokenStore : ICatalogBatchStore
    {
        public Guid Broken { get; } = Guid.NewGuid();
        public Guid Next { get; } = Guid.NewGuid();
        public List<Guid> Tried { get; } = [];

        public Task<IReadOnlyList<DueCatalogBatch>> GetDueBatches() =>
            Task.FromResult<IReadOnlyList<DueCatalogBatch>>([new(Broken, "Broken", default, false), new(Next, "Next", default, false)]);

        public Task<CatalogBatchResult> ApplyStoredBatch(Guid id)
        {
            Tried.Add(id);
            return Task.FromResult(new CatalogBatchResult { Status = id == Broken ? CatalogResultStatus.StorageError : CatalogResultStatus.Success });
        }

        public Task<CatalogBatchResult> EndStoredBatch(Guid id) => throw new NotSupportedException();
        public Task<CatalogBatchResult> CancelStoredBatch(Guid id) => throw new NotSupportedException();
        public Task<CatalogBatchResult> ScheduleBatch(CatalogBatchScheduleDto schedule) => throw new NotSupportedException();
        public Task<IReadOnlyList<StoredCatalogBatchDto>> GetStoredBatches(params CatalogBatchStatus[] statuses) => throw new NotSupportedException();
        public Task<CatalogBatch?> GetStoredBatchContent(Guid id) => throw new NotSupportedException();
    }
}
