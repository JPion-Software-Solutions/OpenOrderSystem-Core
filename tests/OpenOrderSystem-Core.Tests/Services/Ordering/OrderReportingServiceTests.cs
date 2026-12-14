using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Config;
using OpenOrderSystem.Core.Services.Ordering;
using OpenOrderSystem.Core.Services.Ordering.OrderNumbers;
using OpenOrderSystem.Core.Services.Ordering.Reporting;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

namespace OpenOrderSystem.Core.Tests.Services.Ordering;

[Collection(ConfigStoreCacheCollection.Name)]
public sealed class OrderReportingServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 27);

    /// <summary>The fallback numbering: these tests never set business day zero.</summary>
    private static readonly OrderNumbering Numbering = new(OrderingConfigKeys.DefaultBusinessDayZero);


    /// <summary>2026-11-27 17:00 UTC is 12:00 in America/Detroit (EST, UTC-5).</summary>
    private static readonly DateTimeOffset NoonDetroit = new(2026, 11, 27, 17, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<SqliteOosDbContext> _options;
    private readonly Dictionary<string, (Product Product, ProductSnapshot Snapshot)> _products = new();
    private Guid _stageId;
    private int _sequence;

    public OrderReportingServiceTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options;
    }

    public void Dispose() => _connection.Dispose();

    private SqliteOosDbContext NewContext() => new(_options);

    private sealed class Factory(Func<SqliteOosDbContext> create) : IDbContextFactory<OosDbContext>
    {
        public OosDbContext CreateDbContext() => create();
    }

    private DatabaseOrderReportingService NewService()
    {
        var store = new DatabaseConfigurationStore<SqliteOosDbContext>(NewContext(), NullLogger<DatabaseConfigurationStore<SqliteOosDbContext>>.Instance);
        return new DatabaseOrderReportingService(new Factory(NewContext), store, store, Catalog);
    }

    private static readonly OrderReportSectionCatalog Catalog = new([
        new StatusSection(), new SalesSection(), new WasteSection(), new CompSection(), new CanceledSection(),
        new SalesByOriginSection(), new SalesByHourSection(), new ProductsSection()
    ]);

    private static OrderReportBob All(ReportPeriod period) => new OrderReportBob(period).WithAllSections();

    private async Task SeedAsync()
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync();

        var header = new OrderStageHeader { Name = "Pickup" };
        var stage = new OrderStage { Name = "Prep", Header = header, Flags = OrderStageFlags.IsInitial };
        db.AddRange(header, stage);
        foreach (var name in new[] { "Pizza", "Soda", "Wings" })
        {
            var product = new Product { Name = name };
            var snapshot = new ProductSnapshot { Product = product, SnapshotJson = "{}" };
            db.AddRange(product, snapshot);
            _products[name] = (product, snapshot);
        }
        await db.SaveChangesAsync();
        _stageId = stage.Id;

        var store = new DatabaseConfigurationStore<SqliteOosDbContext>(db, NullLogger<DatabaseConfigurationStore<SqliteOosDbContext>>.Instance);
        await store.SetLocalTimezone("America/Detroit");
        // Written every time: the config store's cache is shared across tests, and a write refreshes it.
        await SetScheduleAsync(Daily(new(7, 0), new(22, 0)));
    }

    /// <summary>A store-local time on <see cref="Today"/> in America/Detroit (EST, UTC-5), or days after it.</summary>
    private static DateTimeOffset Detroit(int hour, int minute = 0, int daysAfter = 0) =>
        new DateTimeOffset(2026, 11, 27, hour, minute, 0, TimeSpan.FromHours(-5)).AddDays(daysAfter);

    /// <summary>A site schedule (no channels) open the same hours every day.</summary>
    private static Schedule Daily(TimeOnly start, TimeOnly end, params ScheduleOverride[] overrides) => new()
    {
        Name = "Store",
        Days = Enum.GetValues<DayOfWeek>().ToDictionary(d => d, _ => new ScheduleDay(start, end)),
        Overrides = overrides.ToList()
    };

    private async Task SetScheduleAsync(Schedule? site, TimeOnly endOfDay = default)
    {
        await using var db = NewContext();
        var store = new DatabaseConfigurationStore<SqliteOosDbContext>(db, NullLogger<DatabaseConfigurationStore<SqliteOosDbContext>>.Instance);
        await store.SetConfigurationAsync(OrderingConfigKeys.Schedules, new ScheduleSet { Schedules = site is null ? [] : [site] });
        await store.SetConfigurationAsync(OrderingConfigKeys.EndOfDay, endOfDay);
    }

    private enum State { Queued, InStage, Orphaned }

    private async Task<OrderHeader> AddOrderAsync(State state, DateTimeOffset placed, string origin = "online",
        OrderHeaderFlags flags = OrderHeaderFlags.None, DateOnly? day = null, params (string Product, decimal Price, int Qty)[] lines)
    {
        await using var db = NewContext();
        var order = new OrderHeader
        {
            OrderNumber = Numbering.RangeFor(day ?? Today).First + _sequence++,
            OrderDate = placed,
            AssignedTimeSlot = placed.AddMinutes(30),
            OrderOrigin = origin,
            Flags = flags,
            CurrentStageId = state == State.InStage ? _stageId : null,
            LineItems = lines.Select(l => new OrderLine
            {
                ProductSnapshotId = _products[l.Product].Snapshot.Id,
                ProductId = _products[l.Product].Product.Id,
                ProductName = l.Product,
                UnitPrice = l.Price,
                Quantity = l.Qty
            }).ToList()
        };
        db.Orders.Add(order);
        if (state == State.Queued)
            db.OrderQueue.Add(new OrderQueue { OrderHeaderId = order.Id, ScheduledFor = order.AssignedTimeSlot, EntryStageId = _stageId });
        await db.SaveChangesAsync();
        return order;
    }

    [Fact]
    public async Task Every_order_gets_exactly_one_status_and_orders_in_neither_queue_nor_stage_count_as_canceled()
    {
        await SeedAsync();
        await AddOrderAsync(State.Queued, NoonDetroit, lines: ("Pizza", 10m, 1));
        await AddOrderAsync(State.InStage, NoonDetroit, lines: ("Pizza", 10m, 1));
        await AddOrderAsync(State.InStage, NoonDetroit, flags: OrderHeaderFlags.IsFulfilled, lines: ("Pizza", 10m, 1));
        await AddOrderAsync(State.InStage, NoonDetroit, flags: OrderHeaderFlags.IsCanceled, lines: ("Pizza", 10m, 2));
        await AddOrderAsync(State.Orphaned, NoonDetroit, lines: ("Soda", 2m, 1));

        var report = await NewService().GetOrderReportAsync(All(ReportPeriod.Day(Today)));

        Assert.Equal(new OrderStatusCounts(Placed: 5, Queued: 1, InProgress: 1, Fulfilled: 1, Canceled: 2), report.Get(StatusSection.ReportKey));
        Assert.Equal(new SalesFigures(2, 3, 22m, 11m), report.Get(CanceledSection.ReportKey));
        Assert.Equal(new SalesFigures(3, 3, 30m, 10m), report.Get(SalesSection.ReportKey));
    }

    [Fact]
    public async Task Waste_and_comp_are_reported_on_their_own_and_left_out_of_sales()
    {
        await SeedAsync();
        await AddOrderAsync(State.InStage, NoonDetroit, lines: ("Pizza", 12m, 1));
        await AddOrderAsync(State.InStage, NoonDetroit, flags: OrderHeaderFlags.IsWaste, lines: ("Pizza", 12m, 1));
        await AddOrderAsync(State.InStage, NoonDetroit, flags: OrderHeaderFlags.IsComp, lines: ("Wings", 9m, 2));

        var report = await NewService().GetOrderReportAsync(All(ReportPeriod.Day(Today)));

        Assert.Equal(new SalesFigures(1, 1, 12m, 12m), report.Get(SalesSection.ReportKey));
        Assert.Equal(new SalesFigures(1, 1, 12m, 12m), report.Get(WasteSection.ReportKey));
        Assert.Equal(new SalesFigures(1, 2, 18m, 18m), report.Get(CompSection.ReportKey));
        Assert.Equal(["Pizza"], report.Get(ProductsSection.ReportKey).Select(p => p.ProductName));
    }

    [Fact]
    public async Task Breakdowns_by_origin_hour_and_product()
    {
        await SeedAsync();
        await AddOrderAsync(State.InStage, NoonDetroit, "online", lines: [("Pizza", 10m, 2), ("Soda", 2m, 3)]);
        await AddOrderAsync(State.InStage, NoonDetroit.AddMinutes(45), "counter", lines: ("Soda", 2m, 1));
        await AddOrderAsync(State.InStage, NoonDetroit.AddHours(2), "online", lines: ("Wings", 9m, 1));

        var report = await NewService().GetOrderReportAsync(All(ReportPeriod.Day(Today)));

        Assert.Equal([("online", 35m), ("counter", 2m)], report.Get(SalesByOriginSection.ReportKey).Select(o => (o.Origin, o.Figures.Subtotal)));
        var byHour = report.Get(SalesByHourSection.ReportKey);
        Assert.Equal(Enumerable.Range(7, 15), byHour.Hours.Select(h => h.Hour));
        Assert.Equal([(12, 2), (14, 1)], byHour.Hours.Where(h => h.Figures.Orders > 0).Select(h => (h.Hour, h.Figures.Orders)));
        Assert.Null(byHour.OutOfHours);
        Assert.Equal([("Soda", 4, 8m, 2), ("Pizza", 2, 20m, 1), ("Wings", 1, 9m, 1)],
            report.Get(ProductsSection.ReportKey).Select(p => (p.ProductName, p.Quantity, p.Revenue, p.Orders)));
    }

    [Fact]
    public async Task Sales_by_hour_adds_an_out_of_hours_group_only_for_orders_outside_site_hours()
    {
        await SeedAsync();
        await AddOrderAsync(State.InStage, Detroit(6, 30), "just-fucking-work", lines: ("Pizza", 10m, 1));
        await AddOrderAsync(State.InStage, Detroit(12), lines: ("Soda", 2m, 1));
        await AddOrderAsync(State.InStage, Detroit(21, 59), lines: ("Soda", 2m, 1));
        await AddOrderAsync(State.InStage, Detroit(22, 15), "web", lines: ("Wings", 9m, 1));

        var byHour = (await NewService().GetOrderReportAsync(All(ReportPeriod.Day(Today)))).Get(SalesByHourSection.ReportKey);

        Assert.Equal([(12, 1), (21, 1)], byHour.Hours.Where(h => h.Figures.Orders > 0).Select(h => (h.Hour, h.Figures.Orders)));
        Assert.Equal(new SalesFigures(2, 2, 19m, 9.5m), byHour.OutOfHours);
    }

    [Fact]
    public async Task Sales_by_hour_runs_past_midnight_in_business_day_order()
    {
        await SeedAsync();
        await SetScheduleAsync(Daily(new(11, 0), new(1, 30)), endOfDay: new(2, 0));
        await AddOrderAsync(State.InStage, Detroit(23, 30), lines: ("Soda", 2m, 1));
        await AddOrderAsync(State.InStage, Detroit(1, 0, daysAfter: 1), lines: ("Soda", 2m, 1));
        await AddOrderAsync(State.InStage, Detroit(1, 45, daysAfter: 1), lines: ("Wings", 9m, 1));

        var byHour = (await NewService().GetOrderReportAsync(All(ReportPeriod.Day(Today)))).Get(SalesByHourSection.ReportKey);

        Assert.Equal([.. Enumerable.Range(11, 13), 0, 1], byHour.Hours.Select(h => h.Hour));
        Assert.Equal([(23, 1), (1, 1)], byHour.Hours.Where(h => h.Figures.Orders > 0).Select(h => (h.Hour, h.Figures.Orders)));
        Assert.Equal(new SalesFigures(1, 1, 9m, 9m), byHour.OutOfHours);
    }

    [Fact]
    public async Task Sales_by_hour_counts_every_order_out_of_hours_on_a_closed_day()
    {
        await SeedAsync();
        await SetScheduleAsync(Daily(new(7, 0), new(22, 0), new ScheduleOverride(Today, new ScheduleDay(default, default))));
        await AddOrderAsync(State.InStage, Detroit(12), lines: ("Soda", 2m, 1));

        var byHour = (await NewService().GetOrderReportAsync(All(ReportPeriod.Day(Today)))).Get(SalesByHourSection.ReportKey);

        Assert.Empty(byHour.Hours);
        Assert.Equal(1, byHour.OutOfHours?.Orders);
    }

    [Fact]
    public async Task Period_covers_only_its_business_days()
    {
        await SeedAsync();
        await AddOrderAsync(State.InStage, NoonDetroit.AddDays(-1), day: Today.AddDays(-1), lines: ("Pizza", 10m, 1));
        await AddOrderAsync(State.InStage, NoonDetroit, lines: ("Pizza", 10m, 1));
        await AddOrderAsync(State.InStage, NoonDetroit.AddDays(1), day: Today.AddDays(1), lines: ("Pizza", 10m, 1));

        var service = NewService();
        Assert.Equal(1, (await service.GetOrderReportAsync(All(ReportPeriod.Day(Today)))).Get(StatusSection.ReportKey).Placed);
        Assert.Equal(2, (await service.GetOrderReportAsync(All(new ReportPeriod(Today.AddDays(-1), Today)))).Get(StatusSection.ReportKey).Placed);
    }

    [Fact]
    public async Task Empty_period_gives_zeros_and_a_backwards_period_throws()
    {
        await SeedAsync();
        var service = NewService();

        var report = await service.GetOrderReportAsync(All(ReportPeriod.Day(Today)));
        Assert.Equal(new OrderStatusCounts(0, 0, 0, 0, 0), report.Get(StatusSection.ReportKey));
        Assert.Equal(new SalesFigures(0, 0, 0m, 0m), report.Get(SalesSection.ReportKey));
        Assert.Empty(report.Get(ProductsSection.ReportKey));

        await Assert.ThrowsAsync<ArgumentException>(() => service.GetOrderReportAsync(All(new ReportPeriod(Today, Today.AddDays(-1)))));
    }

    [Fact]
    public async Task Only_requested_sections_are_built_and_line_items_are_only_loaded_when_needed()
    {
        await SeedAsync();
        await AddOrderAsync(State.InStage, NoonDetroit, lines: ("Pizza", 10m, 1));

        var report = await NewService().GetOrderReportAsync(new OrderReportBob(ReportPeriod.Day(Today)).WithStatusCounts());

        Assert.Equal([StatusSection.KeyName], report.Data.Keys);
        Assert.Equal(1, report.Get(StatusSection.ReportKey).Placed);
        Assert.False(report.TryGet(SalesSection.ReportKey, out _));
        Assert.Throws<KeyNotFoundException>(() => report.Get(SalesSection.ReportKey));
    }

    [Fact]
    public async Task A_section_that_reads_data_it_did_not_declare_fails_loudly()
    {
        await SeedAsync();
        await AddOrderAsync(State.InStage, NoonDetroit, lines: ("Pizza", 10m, 1));

        var bob = new OrderReportBob(ReportPeriod.Day(Today)).Add(new UndeclaredLinesSection());

        await Assert.ThrowsAsync<InvalidOperationException>(() => NewService().GetOrderReportAsync(bob));
    }

    [Fact]
    public async Task An_explicit_section_replaces_the_default_from_all_sections()
    {
        await SeedAsync();
        await AddOrderAsync(State.InStage, NoonDetroit, lines: [("Pizza", 10m, 2), ("Soda", 2m, 3), ("Wings", 9m, 1)]);

        var report = await NewService().GetOrderReportAsync(
            new OrderReportBob(ReportPeriod.Day(Today)).WithProducts(top: 1).WithAllSections());

        Assert.Equal(Catalog.Sections.Count, report.Data.Count);
        Assert.Equal(["Soda"], report.Get(ProductsSection.ReportKey).Select(p => p.ProductName));
    }

    [Fact]
    public async Task No_sections_gives_an_empty_report()
    {
        var report = await NewService().GetOrderReportAsync(new OrderReportBob(ReportPeriod.Day(Today)));

        Assert.Empty(report.Data);
    }

    [Fact]
    public void A_week_is_seven_business_days()
    {
        var week = ReportPeriod.Week(Today);

        Assert.Equal(6, week.LastDay.DayNumber - week.FirstDay.DayNumber);
    }

    /// <summary>Counts items without declaring <see cref="OrderReportNeeds.LineItems"/>.</summary>
    private sealed class UndeclaredLinesSection() : OrderReportSection<int>(new ReportKey<int>("test.undeclared"))
    {
        public override OrderReportNeeds Needs => OrderReportNeeds.None;
        public override int Build(OrderReportContext context) => context.Orders.Sum(o => context.LinesOf(o).Count);
    }
}
