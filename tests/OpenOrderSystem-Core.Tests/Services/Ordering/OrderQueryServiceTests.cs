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
using OpenOrderSystem.Core.Services.Ordering.OrderNumbers.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Queries;
using OpenOrderSystem.Core.Services.Ordering.Stages;

namespace OpenOrderSystem.Core.Tests.Services.Ordering;

[Collection(ConfigStoreCacheCollection.Name)]
public sealed class OrderQueryServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 27);
    private static readonly DateOnly Yesterday = Today.AddDays(-1);
    private static readonly DateTimeOffset Noon = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<SqliteOosDbContext> _options;

    public OrderQueryServiceTests()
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

    /// <summary>Confirmation number = order number + 1, so lookups are easy to follow.</summary>
    private sealed class PlusOneCodec : IConfirmationNumberCodec
    {
        public Task<int> ToConfirmationNumberAsync(int orderNumber) => Task.FromResult(orderNumber + 1);

        public Task<int> ToOrderNumberAsync(int confirmationNumber) =>
            confirmationNumber is < 0 or > 99_999_999
                ? throw new ArgumentOutOfRangeException(nameof(confirmationNumber))
                : Task.FromResult(confirmationNumber - 1);
    }

    private DatabaseOrderQueryService NewService()
    {
        var factory = new Factory(NewContext);
        var stages = new OrderStageService(factory, null!, NullLogger<OrderStageService>.Instance);
        // Business-day filters read business day zero from the config store.
        var store = new DatabaseConfigurationStore<SqliteOosDbContext>(NewContext(), NullLogger<DatabaseConfigurationStore<SqliteOosDbContext>>.Instance);
        return new DatabaseOrderQueryService(factory, stages, new PlusOneCodec(), store, store);
    }

    /// <summary>The fallback numbering: these tests never set business day zero.</summary>
    private static readonly OrderNumbering Numbering = new(OrderingConfigKeys.DefaultBusinessDayZero);

    private static int Number(DateOnly day, int sequence) => Numbering.RangeFor(day).First + sequence - 1;

    /// <summary>
    /// Main chain: Received → Prep → Ready → Done. Shadow: "Working" anchored at Prep (rolls up Received and Prep),
    /// "Picked up" anchored at Done (rolls up Ready and Done).
    /// </summary>
    private async Task<(Dictionary<string, OrderStage> main, Dictionary<string, OrderStage> shadow, Guid mainId, Guid shadowId)> SeedChainsAsync()
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync();

        var mainHeader = new OrderStageHeader { Name = "Pickup" };
        var shadowHeader = new OrderStageHeader { Name = "Customer board", ShadowOf = mainHeader };
        db.AddRange(mainHeader, shadowHeader);
        await db.SaveChangesAsync();

        string[] mainNames = ["Received", "Prep", "Ready", "Done"];
        string[] shadowNames = ["Working", "Picked up"];
        var main = mainNames.Select(n => new OrderStage { Name = n, HeaderId = mainHeader.Id }).ToDictionary(s => s.Name);
        var shadow = shadowNames.Select(n => new OrderStage { Name = n, HeaderId = shadowHeader.Id }).ToDictionary(s => s.Name);
        db.OrderStages.AddRange(main.Values);
        db.OrderStages.AddRange(shadow.Values);
        await db.SaveChangesAsync();

        Link(mainNames.Select(n => main[n]).ToList());
        Link(shadowNames.Select(n => shadow[n]).ToList());
        shadow["Working"].ShadowAnchorStageId = main["Prep"].Id;
        shadow["Picked up"].ShadowAnchorStageId = main["Done"].Id;
        await db.SaveChangesAsync();
        return (main, shadow, mainHeader.Id, shadowHeader.Id);
    }

    private static void Link(List<OrderStage> stages)
    {
        for (var i = 0; i < stages.Count; i++)
        {
            stages[i].PreviousStageId = i > 0 ? stages[i - 1].Id : null;
            stages[i].NextStageId = i < stages.Count - 1 ? stages[i + 1].Id : null;
        }
        stages[0].Flags |= OrderStageFlags.IsInitial;
        stages[^1].Flags |= OrderStageFlags.IsTerminal;
    }

    private async Task<OrderHeader> AddOrderAsync(int orderNumber, OrderStage? stage, DateTimeOffset slot,
        OrderHeaderFlags flags = OrderHeaderFlags.None, params (string Name, decimal Price, int Qty)[] lines)
    {
        await using var db = NewContext();
        ProductSnapshot? snapshot = null;
        if (lines.Length > 0)
        {
            var product = new Product { Name = "Test product" };
            snapshot = new ProductSnapshot { Product = product, SnapshotJson = "{}" };
            db.AddRange(product, snapshot);
        }

        var order = new OrderHeader
        {
            OrderNumber = orderNumber,
            OrderDate = slot.AddMinutes(-30),
            AssignedTimeSlot = slot,
            OrderOrigin = "test",
            CurrentStageId = stage?.Id,
            Flags = flags,
            LineItems = lines.Select(l => new OrderLine
            {
                ProductSnapshot = snapshot,
                ProductName = l.Name,
                VariantName = "Large",
                UnitPrice = l.Price,
                Quantity = l.Qty
            }).ToList()
        };
        if (stage is not null)
            order.StageHistory.Add(new OrderStageHistory { StageId = stage.Id, EnteredAt = slot.AddMinutes(-10) });

        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    [Fact]
    public async Task Board_sorts_orders_into_main_stages_in_chain_order_by_time_slot()
    {
        var (main, _, mainId, _) = await SeedChainsAsync();
        await AddOrderAsync(Number(Today, 2), main["Prep"], Noon.AddMinutes(30));
        await AddOrderAsync(Number(Today, 1), main["Prep"], Noon);
        await AddOrderAsync(Number(Today, 3), main["Ready"], Noon);

        var board = Assert.IsType<Core.Services.Ordering.Queries.Dto.OrderStageBoard>(await NewService().GetStageBoardAsync(mainId));

        Assert.False(board.IsShadow);
        Assert.Equal(["Received", "Prep", "Ready", "Done"], board.Stages.Select(s => s.Name));
        Assert.Empty(board.Stages[0].Orders);
        Assert.Equal([Number(Today, 1), Number(Today, 2)], board.Stages[1].Orders.Select(o => o.OrderNumber));
        Assert.Equal([Number(Today, 3)], board.Stages[2].Orders.Select(o => o.OrderNumber));
        Assert.Equal("Prep", board.Stages[1].Orders[0].CurrentStageName);
    }

    [Fact]
    public async Task Board_summaries_carry_their_lines()
    {
        var (main, _, mainId, _) = await SeedChainsAsync();
        await AddOrderAsync(Number(Today, 1), main["Prep"], Noon, OrderHeaderFlags.None,
            ("Soda", 2.00m, 3), ("Pizza", 12.50m, 2));

        var board = await NewService().GetStageBoardAsync(mainId);

        var summary = Assert.Single(board!.Stages.SelectMany(s => s.Orders));
        // By product name, as on the detail.
        Assert.Equal([("Pizza", 2), ("Soda", 3)], summary.Lines.Select(l => (l.ProductName, l.Quantity)));
    }

    [Fact]
    public async Task Shadow_stage_holds_orders_from_every_main_stage_it_covers()
    {
        var (main, shadow, _, shadowId) = await SeedChainsAsync();
        await AddOrderAsync(Number(Today, 1), main["Received"], Noon);
        await AddOrderAsync(Number(Today, 2), main["Prep"], Noon);
        await AddOrderAsync(Number(Today, 3), main["Ready"], Noon);

        var service = NewService();
        var working = await service.GetOrdersInStageAsync(shadow["Working"].Id);
        Assert.Equal([Number(Today, 1), Number(Today, 2)], working!.Select(o => o.OrderNumber));
        var pickedUp = await service.GetOrdersInStageAsync(shadow["Picked up"].Id);
        Assert.Equal([Number(Today, 3)], pickedUp!.Select(o => o.OrderNumber));

        // Every main stage rolls up into a shadow stage, so the board shows every order.
        var board = await service.GetStageBoardAsync(shadowId);
        Assert.True(board!.IsShadow);
        Assert.Equal(3, board.Stages.SelectMany(s => s.Orders).Count());
    }

    [Fact]
    public async Task Filter_can_limit_only_completed_orders_to_a_business_day()
    {
        var (main, _, mainId, _) = await SeedChainsAsync();
        await AddOrderAsync(Number(Yesterday, 1), main["Done"], Noon.AddDays(-1), OrderHeaderFlags.IsFulfilled);
        await AddOrderAsync(Number(Yesterday, 2), main["Ready"], Noon.AddDays(-1));
        await AddOrderAsync(Number(Today, 1), main["Done"], Noon, OrderHeaderFlags.IsFulfilled);

        var service = NewService();
        var completedOnly = new OrderStageFilter { BusinessDay = Today, BusinessDayLimitsCompletedOnly = true };
        var board = await service.GetStageBoardAsync(mainId, completedOnly);
        Assert.Equal([Number(Yesterday, 2), Number(Today, 1)],
            board!.Stages.SelectMany(s => s.Orders).Select(o => o.OrderNumber).Order());

        var todayOnly = await service.GetStageBoardAsync(mainId, new OrderStageFilter { BusinessDay = Today });
        Assert.Equal([Number(Today, 1)], todayOnly!.Stages.SelectMany(s => s.Orders).Select(o => o.OrderNumber));

        var unfiltered = await service.GetStageBoardAsync(mainId);
        Assert.Equal(3, unfiltered!.Stages.Sum(s => s.Orders.Count));
    }

    [Fact]
    public async Task Queue_lists_queued_orders_soonest_first_with_queue_info()
    {
        var (main, _, _, _) = await SeedChainsAsync();
        var later = await AddOrderAsync(Number(Today, 1), null, Noon.AddHours(2), OrderHeaderFlags.IsQueued);
        var sooner = await AddOrderAsync(Number(Today, 2), null, Noon.AddHours(1), OrderHeaderFlags.IsQueued);
        await using (var db = NewContext())
        {
            db.OrderQueue.AddRange(
                new OrderQueue { OrderHeaderId = later.Id, ScheduledFor = later.AssignedTimeSlot, EntryStageId = main["Received"].Id },
                new OrderQueue { OrderHeaderId = sooner.Id, ScheduledFor = sooner.AssignedTimeSlot, EntryStageId = main["Received"].Id });
            await db.SaveChangesAsync();
        }

        var queue = await NewService().GetQueueAsync();

        Assert.Equal([sooner.Id, later.Id], queue.Select(o => o.Id));
        Assert.All(queue, o => Assert.Equal("Received", o.Queue?.EntryStageName));
        Assert.All(queue, o => Assert.Null(o.CurrentStageId));
    }

    [Fact]
    public async Task Detail_has_lines_totals_history_and_confirmation_number()
    {
        var (main, _, _, _) = await SeedChainsAsync();
        var order = await AddOrderAsync(Number(Today, 7), main["Prep"], Noon, OrderHeaderFlags.None,
            ("Pizza", 12.50m, 2), ("Soda", 2.00m, 3));

        var service = NewService();
        var detail = await service.GetOrderByNumberAsync(Number(Today, 7));

        Assert.NotNull(detail);
        Assert.Equal(order.Id, detail.Id);
        Assert.Equal(Number(Today, 7) + 1, detail.ConfirmationNumber);
        Assert.Equal(5, detail.ItemCount);
        Assert.Equal(31.00m, detail.Subtotal);
        Assert.Equal([25.00m, 6.00m], detail.Lines.Select(l => l.LineTotal));
        var visit = Assert.Single(detail.StageHistory);
        Assert.Equal("Prep", visit.StageName);
        Assert.Equal(visit.EnteredAt, detail.StageEnteredAt);
        Assert.Null(detail.Queue);

        Assert.Equal(order.Id, (await service.GetOrderAsync(order.Id))?.Id);
        Assert.Equal(order.Id, (await service.GetOrderByConfirmationNumberAsync(Number(Today, 7) + 1))?.Id);
    }

    [Fact]
    public async Task Summaries_and_details_carry_the_customers_short_name()
    {
        var (main, _, mainId, _) = await SeedChainsAsync();
        var order = await AddOrderAsync(Number(Today, 3), main["Prep"], Noon);
        await using (var db = NewContext())
        {
            var tracked = await db.Orders.SingleAsync(o => o.Id == order.Id);
            // The customer's key is set client-side, so it must be added explicitly to be inserted, not updated.
            var customer = new CustomerRecord { Name = "jane doe" };
            db.Add(customer);
            tracked.CustomerRecord = customer;
            await db.SaveChangesAsync();
        }

        var service = NewService();
        var board = await service.GetStageBoardAsync(mainId);
        var detail = await service.GetOrderAsync(order.Id);

        var summary = Assert.Single(board!.Stages.Single(s => s.Name == "Prep").Orders);
        Assert.Equal("jane doe", summary.CustomerName);
        Assert.Equal("Jane D.", summary.CustomerShortName);
        Assert.Equal("Jane D.", detail!.CustomerShortName);
    }

    [Fact]
    public async Task Chains_list_main_chains_first_then_by_name()
    {
        var (_, _, mainId, shadowId) = await SeedChainsAsync();
        await using (var db = NewContext())
        {
            db.Add(new OrderStageHeader { Name = "Delivery" });
            await db.SaveChangesAsync();
        }

        var chains = await NewService().GetStageChainsAsync();

        // "Customer board" sorts first by name, but it's a shadow, so it comes after both main chains.
        Assert.Equal(["Delivery", "Pickup", "Customer board"], chains.Select(c => c.Name));
        Assert.Equal([false, false, true], chains.Select(c => c.IsShadow));
        Assert.Equal(mainId, chains.Single(c => c.HeaderId == shadowId).ShadowOfHeaderId);
    }

    [Fact]
    public async Task Missing_things_return_null()
    {
        await SeedChainsAsync();
        var service = NewService();

        Assert.Null(await service.GetOrderAsync(Guid.NewGuid()));
        Assert.Null(await service.GetOrderByNumberAsync(1));
        Assert.Null(await service.GetOrderByConfirmationNumberAsync(-5));
        Assert.Null(await service.GetOrdersInStageAsync(Guid.NewGuid()));
        Assert.Null(await service.GetStageBoardAsync(Guid.NewGuid()));
    }
}
