using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Config;
using OpenOrderSystem.Core.Services.EventBus.Actions;
using OpenOrderSystem.Core.Services.EventBus.Dispatch.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Events;
using OpenOrderSystem.Core.Services.EventBus.Events.Interfaces;
using OpenOrderSystem.Core.Services.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Events;
using OpenOrderSystem.Core.Services.Ordering.Jobs;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;
using OpenOrderSystem.Core.Services.UI.Terminal;
using OpenOrderSystem.Core.Services.__BuilderExtensions;
using Quartz;

namespace OpenOrderSystem.Core.Tests.Services.Ordering.Jobs;

[Collection(ConfigStoreCacheCollection.Name)]
public sealed class EndBusinessDayJobTests : IDisposable
{
    private static readonly TimeSpan EST = TimeSpan.FromHours(-5);
    private static readonly TimeSpan EDT = TimeSpan.FromHours(-4);

    private static readonly Lazy<ISystemEventCatalog> Catalog = new(() =>
    {
        var bob = WebApplication.CreateBuilder();
        bob.AddOosEventBusServices();
        return bob.Services.BuildServiceProvider().GetRequiredService<ISystemEventCatalog>();
    });

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<SqliteOosDbContext> _options;

    public EndBusinessDayJobTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options;
    }

    public void Dispose() => _connection.Dispose();

    private SqliteOosDbContext NewContext() => new(_options);

    private async Task SeedAsync(TimeOnly endOfDay, ScheduleSet? schedules = null, int retentionDays = OrderingConfigKeys.DefaultOverrideRetentionDays)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync();
        var store = NewStore(db);
        await store.SetLocalTimezone("America/Detroit");
        // Written every time: the config store's cache is shared across tests, and a write refreshes it.
        await store.SetConfigurationAsync(OrderingConfigKeys.EndOfDay, endOfDay);
        await store.SetConfigurationAsync(OrderingConfigKeys.OverrideRetentionDays, retentionDays);
        await store.SetConfigurationAsync(OrderingConfigKeys.Schedules, schedules ?? new ScheduleSet());
    }

    private static readonly ScheduleDay Closed = new(default, default);

    private static ScheduleSet WithOverrides(params DateOnly[] dates) => new()
    {
        Schedules =
        [
            new Schedule { Name = "Store", Overrides = dates.Take(2).Select(d => new ScheduleOverride(d, Closed)).ToList() },
            new Schedule { Name = "Web", Channels = ["web"], Overrides = dates.Skip(2).Select(d => new ScheduleOverride(d, Closed)).ToList() }
        ]
    };

    private async Task<List<DateOnly>> OverrideDatesAsync()
    {
        await using var db = NewContext();
        var set = await NewStore(db).GetConfigurationAsync<ScheduleSet>(OrderingConfigKeys.Schedules);
        return set!.Schedules.SelectMany(s => s.Overrides).Select(o => o.Date).Order().ToList();
    }

    private static DatabaseConfigurationStore<SqliteOosDbContext> NewStore(SqliteOosDbContext db) =>
        new(db, NullLogger<DatabaseConfigurationStore<SqliteOosDbContext>>.Instance);

    private async Task RunAsync(DateTimeOffset scheduled, DateTimeOffset? fired = null)
    {
        await using var db = NewContext();
        var store = NewStore(db);
        var unenrolledTerminals = new UnenrolledTerminalConfigStore(store, NullLogger<UnenrolledTerminalConfigStore>.Instance);
        var job = new EndBusinessDayJob(new OutboxSystemEventBus(Catalog.Value, new NoWakeSignal()), db, store, store, unenrolledTerminals, NullLogger<EndBusinessDayJob>.Instance);
        await job.Execute(FakeJobContext.Create(scheduled, fired ?? scheduled));
    }

    private async Task<List<DateOnly>> ClosedDaysAsync()
    {
        await using var db = NewContext();
        var payloads = await db.OutboxEvents.Where(e => e.EventKey == "business-day.closed").Select(e => e.Payload).ToListAsync();
        return payloads.Select(p => JsonSerializer.Deserialize<BusinessDayClosed>(p, RuleActionSettings.EventOptions)!.BusinessDate).ToList();
    }

    [Fact]
    public async Task Closes_the_day_that_ended_at_end_of_day_once()
    {
        await SeedAsync(new TimeOnly(2, 0));
        var endOfFriday = new DateTimeOffset(2026, 11, 28, 2, 0, 0, EST);

        await RunAsync(endOfFriday);
        await RunAsync(endOfFriday);

        Assert.Equal([new DateOnly(2026, 11, 27)], await ClosedDaysAsync());
    }

    [Fact]
    public async Task A_late_catch_up_still_closes_the_scheduled_day()
    {
        await SeedAsync(new TimeOnly(2, 0));

        await RunAsync(new DateTimeOffset(2026, 11, 28, 2, 0, 0, EST), fired: new DateTimeOffset(2026, 11, 28, 9, 30, 0, EST));

        Assert.Equal([new DateOnly(2026, 11, 27)], await ClosedDaysAsync());
    }

    [Fact]
    public async Task A_fire_pushed_past_the_spring_forward_gap_closes_the_previous_day()
    {
        await SeedAsync(new TimeOnly(2, 0));

        // 2027-03-14 02:00 doesn't exist in Detroit; the first moment after the gap is 03:00 EDT.
        await RunAsync(new DateTimeOffset(2027, 3, 14, 3, 0, 0, EDT));

        Assert.Equal([new DateOnly(2027, 3, 13)], await ClosedDaysAsync());
    }

    [Fact]
    public async Task Prunes_overrides_older_than_the_retention_period_from_every_schedule()
    {
        var closed = new DateOnly(2026, 11, 27);
        await SeedAsync(new TimeOnly(2, 0), WithOverrides(closed.AddDays(-31), closed.AddDays(-30), closed.AddDays(-45), closed.AddDays(10)), retentionDays: 30);

        await RunAsync(new DateTimeOffset(2026, 11, 28, 2, 0, 0, EST));

        Assert.Equal([closed.AddDays(-30), closed.AddDays(10)], await OverrideDatesAsync());
    }

    [Fact]
    public async Task Zero_retention_keeps_the_closed_day_and_prunes_even_when_already_closed()
    {
        var closed = new DateOnly(2026, 11, 27);
        var endOfDay = new DateTimeOffset(2026, 11, 28, 2, 0, 0, EST);
        await SeedAsync(new TimeOnly(2, 0), retentionDays: 0);
        await RunAsync(endOfDay);

        await SeedAsync(new TimeOnly(2, 0), WithOverrides(closed.AddDays(-1), closed), retentionDays: 0);
        await RunAsync(endOfDay);

        Assert.Equal([closed], await OverrideDatesAsync());
        Assert.Equal([closed], await ClosedDaysAsync());
    }

    /// <summary>An <see cref="IJobExecutionContext"/> with only the fire times and cancellation token.</summary>
    /// <summary>The job's events are only checked in the outbox, so waking the dispatcher does nothing.</summary>
    private sealed class NoWakeSignal : IEventDispatchSignalService
    {
        public void RequestDispatch() { }
        public void DispatchStarted() { }
    }

    private class FakeJobContext : DispatchProxy
    {
        private DateTimeOffset _scheduled;
        private DateTimeOffset _fired;

        public static IJobExecutionContext Create(DateTimeOffset scheduled, DateTimeOffset fired)
        {
            var context = Create<IJobExecutionContext, FakeJobContext>();
            var fake = (FakeJobContext)(object)context;
            fake._scheduled = scheduled.ToUniversalTime();
            fake._fired = fired.ToUniversalTime();
            return context;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "get_" + nameof(IJobExecutionContext.ScheduledFireTimeUtc) => (DateTimeOffset?)_scheduled,
            "get_" + nameof(IJobExecutionContext.FireTimeUtc) => _fired,
            "get_" + nameof(IJobExecutionContext.CancellationToken) => CancellationToken.None,
            _ => throw new NotSupportedException(method?.Name)
        };
    }
}
