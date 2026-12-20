using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Config;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

namespace OpenOrderSystem.Core.Tests.Services.Ordering;

[Collection(ConfigStoreCacheCollection.Name)]
public sealed class TimekeepingServiceTests : IDisposable
{
    /// <summary>A Friday in November, when Detroit is on EST (UTC-5).</summary>
    private static readonly DateOnly Friday = new(2026, 11, 27);

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<SqliteOosDbContext> _options;
    private readonly SettableClock _clock = new();
    private readonly ServiceProvider _services;

    public TimekeepingServiceTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options;

        var services = new ServiceCollection();
        services.AddScoped(_ => NewStore(NewContext()));
        services.AddScoped<IConfigurationStore>(sp => sp.GetRequiredService<DatabaseConfigurationStore<SqliteOosDbContext>>());
        services.AddScoped<ITimeNormalizationService>(sp => sp.GetRequiredService<DatabaseConfigurationStore<SqliteOosDbContext>>());
        _services = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    private SqliteOosDbContext NewContext() => new(_options);

    private static DatabaseConfigurationStore<SqliteOosDbContext> NewStore(SqliteOosDbContext db) =>
        new(db, NullLogger<DatabaseConfigurationStore<SqliteOosDbContext>>.Instance);

    /// <summary>A clock tests can set to any time, earlier ones included, unlike <c>FakeTimeProvider</c>.</summary>
    private sealed class SettableClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

        public void SetUtcNow(DateTimeOffset now) => _now = now.ToUniversalTime();

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class Factory(Func<SqliteOosDbContext> create) : IDbContextFactory<OosDbContext>
    {
        public OosDbContext CreateDbContext() => create();
    }

    private TimekeepingService NewService() => new(
        _services.GetRequiredService<IServiceScopeFactory>(), new Factory(NewContext),
        NullLogger<TimekeepingService>.Instance, _clock);

    /// <summary>
    /// Writes every setting timekeeping reads. Written every time: the config store's cache is shared across tests,
    /// and a write refreshes it.
    /// </summary>
    private async Task SeedAsync(ScheduleSet schedules, TimeOnly endOfDay = default, bool acceptingOrders = true, int perPeriod = 4)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync();
        var store = NewStore(db);
        await store.SetLocalTimezone("America/Detroit");
        await store.SetConfigurationAsync(OrderingConfigKeys.Schedules, schedules);
        await store.SetConfigurationAsync(OrderingConfigKeys.EndOfDay, endOfDay);
        await store.SetConfigurationAsync(OrderingConfigKeys.AcceptingOrders, acceptingOrders);
        await store.SetConfigurationAsync(OrderingConfigKeys.SlotsPerPeriod, perPeriod);
        await store.SetConfigurationAsync(OrderingConfigKeys.SlotPeriodMinutes, 15);
        await store.SetConfigurationAsync(OrderingConfigKeys.LeadMinutes, 20);
        await store.SetConfigurationAsync(OrderingConfigKeys.HoldMinutes, 10);
    }

    private static Schedule Daily(string name, TimeOnly start, TimeOnly end, string[]? channels = null, params ScheduleOverride[] overrides) => new()
    {
        Name = name,
        Channels = channels is null ? null : [.. channels],
        Days = Enum.GetValues<DayOfWeek>().ToDictionary(d => d, _ => new ScheduleDay(start, end)),
        Overrides = [.. overrides]
    };

    /// <summary>The dev setup: the store 07:00–22:00 and web 08:00–21:30.</summary>
    private static ScheduleSet DevSchedules() => new()
    {
        Schedules =
        [
            Daily("Store", new(7, 0), new(22, 0)),
            Daily("Web", new(8, 0), new(21, 30), ["web"])
        ]
    };

    /// <summary>A Detroit local time, on EST unless an offset is given.</summary>
    private static DateTimeOffset Detroit(int year, int month, int day, int hour, int minute = 0, int second = 0, int ms = 0, int offsetHours = -5) =>
        new(year, month, day, hour, minute, second, ms, TimeSpan.FromHours(offsetHours));

    private static DateTimeOffset OnFriday(int hour, int minute = 0) => Detroit(2026, 11, 27, hour, minute);

    private async Task<bool> AcceptingAtAsync(DateTimeOffset now, string? channel = null)
    {
        _clock.SetUtcNow(now);
        return await NewService().IsAcceptingOrdersAsync(channel);
    }

    [Fact]
    public async Task Accepts_orders_from_open_up_to_but_not_including_close()
    {
        await SeedAsync(DevSchedules());

        Assert.False(await AcceptingAtAsync(OnFriday(6, 59)));
        Assert.True(await AcceptingAtAsync(OnFriday(7, 0)));
        Assert.True(await AcceptingAtAsync(OnFriday(21, 59)));
        Assert.False(await AcceptingAtAsync(OnFriday(22, 0)));
    }

    [Fact]
    public async Task A_channel_uses_its_own_schedule_ignoring_case_and_others_fall_back_to_the_site()
    {
        await SeedAsync(DevSchedules());

        Assert.False(await AcceptingAtAsync(OnFriday(7, 30), "web"));
        Assert.True(await AcceptingAtAsync(OnFriday(8, 0), "WEB"));
        Assert.False(await AcceptingAtAsync(OnFriday(21, 30), "web"));
        Assert.True(await AcceptingAtAsync(OnFriday(7, 30), "kiosk"));
        Assert.True(await AcceptingAtAsync(OnFriday(7, 30)));
    }

    [Fact]
    public async Task A_channel_never_takes_orders_outside_the_store_hours()
    {
        await SeedAsync(new ScheduleSet
        {
            Schedules = [Daily("Store", new(7, 0), new(22, 0)), Daily("Web", new(6, 0), new(23, 0), ["web"])]
        });

        Assert.False(await AcceptingAtAsync(OnFriday(6, 30), "web"));
        Assert.True(await AcceptingAtAsync(OnFriday(7, 0), "web"));
        Assert.True(await AcceptingAtAsync(OnFriday(21, 59), "web"));
        Assert.False(await AcceptingAtAsync(OnFriday(22, 0), "web"));

        _clock.SetUtcNow(OnFriday(5));
        var slots = await NewService().GetSlotsAsync(Friday, "web");
        Assert.Equal(OnFriday(7, 0), slots[0].Slot);
        Assert.Equal(OnFriday(21, 45), slots[^1].Slot);
    }

    [Fact]
    public async Task Closing_the_store_for_a_date_closes_every_channel_and_a_short_day_shortens_them()
    {
        var closedFriday = new ScheduleOverride(Friday, new ScheduleDay(default, default));
        var shortSaturday = new ScheduleOverride(Friday.AddDays(1), new ScheduleDay(new(7, 0), new(12, 0)));
        await SeedAsync(new ScheduleSet
        {
            Schedules =
            [
                Daily("Store", new(7, 0), new(22, 0), null, closedFriday, shortSaturday),
                Daily("Web", new(8, 0), new(21, 30), ["web"])
            ]
        });

        Assert.False(await AcceptingAtAsync(OnFriday(12), "web"));
        Assert.True(await AcceptingAtAsync(Detroit(2026, 11, 28, 11, 45), "web"));
        Assert.False(await AcceptingAtAsync(Detroit(2026, 11, 28, 12, 0), "web"));
        Assert.False(await AcceptingAtAsync(Detroit(2026, 11, 28, 7, 30), "web"));
    }

    [Fact]
    public async Task Without_store_hours_no_channel_takes_orders()
    {
        await SeedAsync(new ScheduleSet { Schedules = [Daily("Web", new(8, 0), new(21, 30), ["web"])] });

        Assert.False(await AcceptingAtAsync(OnFriday(12), "web"));
    }

    [Fact]
    public async Task The_switch_and_a_missing_schedule_both_close_ordering()
    {
        await SeedAsync(DevSchedules(), acceptingOrders: false);
        Assert.False(await AcceptingAtAsync(OnFriday(12)));

        await SeedAsync(new ScheduleSet());
        Assert.False(await AcceptingAtAsync(OnFriday(12)));
        _clock.SetUtcNow(OnFriday(12));
        Assert.Empty(await NewService().GetSlotsAsync(Friday));
    }

    [Fact]
    public async Task Hours_past_midnight_belong_to_the_business_day_they_opened()
    {
        await SeedAsync(new ScheduleSet { Schedules = [Daily("Store", new(11, 0), new(1, 30))] }, endOfDay: new(2, 0));

        Assert.True(await AcceptingAtAsync(Detroit(2026, 11, 28, 1, 0)));
        Assert.False(await AcceptingAtAsync(Detroit(2026, 11, 28, 1, 30)));

        _clock.SetUtcNow(OnFriday(9));
        var slots = await NewService().GetSlotsAsync(Friday);

        Assert.Equal(58, slots.Count); // 11:00 to 01:30 is 14.5 hours of 15-minute slots.
        Assert.Equal(OnFriday(11), slots[0].Slot);
        Assert.Equal(Detroit(2026, 11, 28, 1, 15), slots[^1].Slot);
    }

    [Fact]
    public async Task With_a_midnight_end_of_day_hours_past_midnight_are_closed()
    {
        await SeedAsync(new ScheduleSet { Schedules = [Daily("Store", new(11, 0), new(1, 30))] });

        Assert.False(await AcceptingAtAsync(OnFriday(12)));
        Assert.Empty(await NewService().GetSlotsAsync(Friday));
    }

    [Fact]
    public async Task An_override_replaces_the_weekday_hours_for_its_date()
    {
        var closedFriday = new ScheduleOverride(Friday, new ScheduleDay(default, default));
        var shortSaturday = new ScheduleOverride(Friday.AddDays(1), new ScheduleDay(new(9, 0), new(10, 0)));
        await SeedAsync(new ScheduleSet { Schedules = [Daily("Store", new(7, 0), new(22, 0), null, closedFriday, shortSaturday)] });

        Assert.False(await AcceptingAtAsync(OnFriday(12)));
        Assert.Empty(await NewService().GetSlotsAsync(Friday));
        Assert.Equal(4, (await NewService().GetSlotsAsync(Friday.AddDays(1))).Count);
    }

    [Fact]
    public async Task A_schedule_closed_for_one_millisecond_is_open_until_that_last_millisecond()
    {
        await SeedAsync(new ScheduleSet { Schedules = [Daily("Store", new(0, 0), new(23, 59, 59, 999))] });

        Assert.True(await AcceptingAtAsync(OnFriday(0, 0)));
        Assert.True(await AcceptingAtAsync(Detroit(2026, 11, 27, 23, 59, 59, 998)));
        Assert.False(await AcceptingAtAsync(Detroit(2026, 11, 27, 23, 59, 59, 999)));

        var slots = await NewService().GetSlotsAsync(Friday);
        Assert.Equal(96, slots.Count);
        Assert.Equal(OnFriday(23, 45), slots[^1].Slot);
    }

    [Fact]
    public async Task Slots_skipped_by_the_spring_forward_gap_are_left_out()
    {
        await SeedAsync(new ScheduleSet { Schedules = [Daily("Store", new(0, 0), new(4, 0))] });
        var springForward = new DateOnly(2027, 3, 14);
        _clock.SetUtcNow(Detroit(2027, 3, 13, 12, 0));

        var slots = await NewService().GetSlotsAsync(springForward);

        // 00:00–01:45 EST and 03:00–03:45 EDT; 02:00–02:45 doesn't exist.
        Assert.Equal(12, slots.Count);
        Assert.Equal(Detroit(2027, 3, 14, 1, 45), slots[7].Slot);
        Assert.Equal(Detroit(2027, 3, 14, 3, 0, offsetHours: -4), slots[8].Slot);
    }

    [Fact]
    public async Task Slots_inside_the_lead_time_are_not_selectable()
    {
        await SeedAsync(DevSchedules());
        _clock.SetUtcNow(OnFriday(12, 0));

        var slots = await NewService().GetSlotsAsync(Friday);

        Assert.False(slots.Single(s => s.Slot == OnFriday(12, 15)).IsSelectable);
        Assert.True(slots.Single(s => s.Slot == OnFriday(12, 30)).IsSelectable);
    }

    [Fact]
    public async Task Asap_holds_take_the_first_selectable_slot_until_it_is_full()
    {
        await SeedAsync(DevSchedules(), perPeriod: 1);
        _clock.SetUtcNow(OnFriday(12, 0));
        var service = NewService();

        var first = await service.HoldSlotAsync(Guid.NewGuid(), requested: null);
        var second = await service.HoldSlotAsync(Guid.NewGuid(), requested: null);

        Assert.Equal(OnFriday(12, 30), first.Hold?.Slot);
        Assert.Equal(OnFriday(12, 45), second.Hold?.Slot);
    }

    [Fact]
    public async Task Holding_outside_the_channels_hours_is_refused()
    {
        await SeedAsync(DevSchedules());
        _clock.SetUtcNow(OnFriday(7, 30));

        var result = await NewService().HoldSlotAsync(Guid.NewGuid(), requested: null, channel: "web");

        Assert.Equal(SlotHoldStatus.NotAcceptingOrders, result.Status);
    }

    [Fact]
    public async Task Channel_statuses_list_the_site_first_then_each_channel_once()
    {
        var schedules = DevSchedules();
        schedules.Schedules.Add(Daily("Web again", new(1, 0), new(2, 0), ["Web"]));
        await SeedAsync(schedules);
        _clock.SetUtcNow(OnFriday(7, 30));

        var statuses = await NewService().GetChannelStatusesAsync();

        Assert.Equal([null, "web"], statuses.Select(s => s.Channel));
        Assert.Equal(["Store", "Web"], statuses.Select(s => s.Schedule));
        Assert.Equal([true, false], statuses.Select(s => s.IsAcceptingOrders));
        Assert.Equal(OnFriday(8, 0), statuses[1].Opens);
        Assert.Equal(OnFriday(21, 30), statuses[1].Closes);
    }
}
