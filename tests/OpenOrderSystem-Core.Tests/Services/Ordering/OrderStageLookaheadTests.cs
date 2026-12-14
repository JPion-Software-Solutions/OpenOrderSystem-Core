using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Ordering.Stages;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Interfaces;

namespace OpenOrderSystem.Core.Tests.Services.Ordering;

/// <summary>
/// The ordering job looks one run ahead: orders due before its next run are promoted or advanced on this one. The
/// stage service reads the real clock, so due times here are set relative to now, well clear of the edges.
/// </summary>
public sealed class OrderStageLookaheadTests : IDisposable
{
    private static readonly TimeSpan Lead = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(20);

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<SqliteOosDbContext> _options;

    public OrderStageLookaheadTests()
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

    /// <summary>Answers only the lead time, which is all promotion asks for.</summary>
    private sealed class LeadOnlyTimekeeping : ITimekeepingService
    {
        public Task<TimeSpan> GetLeadTimeAsync() => Task.FromResult(Lead);
        public Task<bool> IsAcceptingOrdersAsync(string? channel = null) => throw new NotSupportedException();
        public Task<IReadOnlyList<ChannelOrderingStatus>> GetChannelStatusesAsync() => throw new NotSupportedException();
        public Task<IReadOnlyList<SlotAvailability>> GetSlotsAsync(DateOnly businessDay, string? channel = null) => throw new NotSupportedException();
        public Task<SlotHoldResult> HoldSlotAsync(Guid cartId, DateTimeOffset? requested, string? channel = null) => throw new NotSupportedException();
        public SlotHold? GetHold(Guid cartId) => throw new NotSupportedException();
        public SlotHold? ClaimHold(Guid cartId) => throw new NotSupportedException();
        public void CompleteHold(Guid cartId) => throw new NotSupportedException();
        public void UnclaimHold(Guid cartId) => throw new NotSupportedException();
        public void ReleaseHold(Guid cartId) => throw new NotSupportedException();
    }

    private OrderStageService NewService() =>
        new(new Factory(NewContext), new LeadOnlyTimekeeping(), NullLogger<OrderStageService>.Instance);

    /// <summary>A two-stage chain: Received, which auto-advances, then Done.</summary>
    private async Task<(OrderStage Received, OrderStage Done)> SeedChainAsync()
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync();

        var header = new OrderStageHeader { Name = "Pickup" };
        db.Add(header);
        await db.SaveChangesAsync();

        var received = new OrderStage { Name = "Received", HeaderId = header.Id, Flags = OrderStageFlags.IsInitial };
        var done = new OrderStage { Name = "Done", HeaderId = header.Id, Flags = OrderStageFlags.IsTerminal };
        db.OrderStages.AddRange(received, done);
        await db.SaveChangesAsync();

        received.NextStageId = done.Id;
        done.PreviousStageId = received.Id;
        await db.SaveChangesAsync();
        return (received, done);
    }

    private async Task<Guid> AddQueuedAsync(OrderStage entry, int orderNumber, DateTimeOffset scheduledFor)
    {
        await using var db = NewContext();
        var order = new OrderHeader
        {
            OrderNumber = orderNumber, OrderDate = DateTimeOffset.UtcNow, AssignedTimeSlot = scheduledFor,
            OrderOrigin = "test", Flags = OrderHeaderFlags.IsQueued
        };
        db.Orders.Add(order);
        db.OrderQueue.Add(new OrderQueue { OrderHeader = order, EntryStageId = entry.Id, ScheduledFor = scheduledFor });
        await db.SaveChangesAsync();
        return order.Id;
    }

    private async Task<Guid> AddInStageAsync(OrderStage stage, int orderNumber, DateTimeOffset advancesAt)
    {
        await using var db = NewContext();
        var order = new OrderHeader
        {
            OrderNumber = orderNumber, OrderDate = DateTimeOffset.UtcNow, AssignedTimeSlot = advancesAt,
            OrderOrigin = "test", CurrentStageId = stage.Id, StageAdvanceTime = advancesAt
        };
        order.StageHistory.Add(new OrderStageHistory { StageId = stage.Id, EnteredAt = DateTimeOffset.UtcNow });
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    }

    private async Task<Guid?> StageOfAsync(Guid orderId)
    {
        await using var db = NewContext();
        return (await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId)).CurrentStageId;
    }

    [Fact]
    public async Task Promotion_moves_an_order_due_within_the_lookahead_early()
    {
        var (received, _) = await SeedChainAsync();
        // Due to drop 10 seconds from now: inside a 20-second lookahead, but not due yet.
        var soon = await AddQueuedAsync(received, 1, DateTimeOffset.UtcNow + Lead + TimeSpan.FromSeconds(10));
        // Due to drop in 5 minutes: beyond the lookahead.
        var later = await AddQueuedAsync(received, 2, DateTimeOffset.UtcNow + Lead + TimeSpan.FromMinutes(5));

        var service = NewService();
        Assert.Equal(0, await service.PromoteDueOrdersAsync());
        Assert.Equal(1, await service.PromoteDueOrdersAsync(Interval));

        Assert.Equal(received.Id, await StageOfAsync(soon));
        Assert.Null(await StageOfAsync(later));
    }

    [Fact]
    public async Task Auto_advance_moves_an_order_due_within_the_lookahead_early()
    {
        var (received, done) = await SeedChainAsync();
        var soon = await AddInStageAsync(received, 1, DateTimeOffset.UtcNow + TimeSpan.FromSeconds(10));
        var later = await AddInStageAsync(received, 2, DateTimeOffset.UtcNow + TimeSpan.FromMinutes(5));

        var service = NewService();
        Assert.Equal(0, await service.AdvanceDueOrdersAsync());
        Assert.Equal(1, await service.AdvanceDueOrdersAsync(Interval));

        Assert.Equal(done.Id, await StageOfAsync(soon));
        Assert.Equal(received.Id, await StageOfAsync(later));
    }
}
