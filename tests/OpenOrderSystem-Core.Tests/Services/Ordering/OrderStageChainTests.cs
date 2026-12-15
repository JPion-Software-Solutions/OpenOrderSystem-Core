using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Ordering.Stages;

namespace OpenOrderSystem.Core.Tests.Services.Ordering;

public sealed class OrderStageChainTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<SqliteOosDbContext> _options;

    public OrderStageChainTests()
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

    private OrderStageService NewService()
        => new(new Factory(NewContext), null!, NullLogger<OrderStageService>.Instance);

    [Fact]
    public async Task Migration_moves_existing_stages_onto_one_main_chain()
    {
        await using (var db = NewContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("AddEventBusOutbox");
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO OrderStages (Id, Name, Description, Flags, IsProtected) VALUES " +
                "('11111111-1111-1111-1111-111111111111', 'Received', '', 1, 1), " +
                "('22222222-2222-2222-2222-222222222222', 'Done', '', 2, 1)");
            await db.Database.MigrateAsync();
        }

        await using (var db = NewContext())
        {
            var header = Assert.Single(await db.OrderStageHeaders.ToListAsync());
            Assert.False(header.IsShadow);
            Assert.All(await db.OrderStages.ToListAsync(), s => Assert.Equal(header.Id, s.HeaderId));
        }
    }

    [Fact]
    public async Task Migration_creates_no_header_on_an_empty_database()
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync();
        Assert.Empty(await db.OrderStageHeaders.ToListAsync());
    }

    /// <summary>
    /// Main chain: Received → Prep → Cook → Ready → Done.
    /// Shadow: "In progress" anchored at Cook (rolls up Received, Prep and Cook), "Ready" anchored at Ready, "Done"
    /// anchored at Done.
    /// </summary>
    private async Task<(Dictionary<string, OrderStage> main, Dictionary<string, OrderStage> shadow, Guid mainId, Guid shadowId)> SeedAsync(
        bool reverseShadowOrder = false)
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync();

        var mainHeader = new OrderStageHeader { Name = "Pickup" };
        var shadowHeader = new OrderStageHeader { Name = "Customer board", ShadowOf = mainHeader };
        db.AddRange(mainHeader, shadowHeader);
        await db.SaveChangesAsync();

        var mainNames = new[] { "Received", "Prep", "Cook", "Ready", "Done" };
        var shadowNames = reverseShadowOrder ? new[] { "Done", "Ready", "In progress" } : new[] { "In progress", "Ready", "Done" };
        var main = mainNames.Select(n => new OrderStage { Name = n, HeaderId = mainHeader.Id }).ToDictionary(s => s.Name);
        var shadow = shadowNames.Select(n => new OrderStage { Name = n, HeaderId = shadowHeader.Id }).ToDictionary(s => s.Name);
        db.OrderStages.AddRange(main.Values);
        db.OrderStages.AddRange(shadow.Values);
        await db.SaveChangesAsync();

        // Doubly-linked rows can't be inserted already linked in one save (EF sees a cycle); link them after.
        // The reversed shadow is stored in a different row order but still linked in chain order.
        Link(mainNames.Select(n => main[n]).ToList());
        Link(new[] { "In progress", "Ready", "Done" }.Select(n => shadow[n]).ToList());
        shadow["In progress"].ShadowAnchorStageId = main["Cook"].Id;
        shadow["Ready"].ShadowAnchorStageId = main["Ready"].Id;
        shadow["Done"].ShadowAnchorStageId = main["Done"].Id;
        shadow["Ready"].Flags |= OrderStageFlags.PlaysAudibleSound | OrderStageFlags.NotifiesCustomerOnStart;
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

    [Fact]
    public async Task Main_chain_resolves_every_stage_to_itself_in_chain_order()
    {
        var (main, _, mainId, _) = await SeedAsync();
        var view = Assert.IsType<OrderStageChainView>(await NewService().GetChainViewAsync(mainId));

        Assert.Equal(["Received", "Prep", "Cook", "Ready", "Done"], view.Stages.Select(s => s.Name));
        foreach (var stage in main.Values)
            Assert.Equal(stage.Id, view.Resolve(stage.Id)?.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shadow_stage_rolls_up_every_main_stage_up_to_and_including_its_anchor(bool reverseShadowOrder)
    {
        var (main, _, _, shadowId) = await SeedAsync(reverseShadowOrder);
        var view = Assert.IsType<OrderStageChainView>(await NewService().GetChainViewAsync(shadowId));

        Assert.True(view.IsValid);
        Assert.Equal(["In progress", "Ready", "Done"], view.Stages.Select(s => s.Name));
        Assert.Equal("In progress", view.Resolve(main["Received"].Id)?.Name);
        Assert.Equal("In progress", view.Resolve(main["Prep"].Id)?.Name);
        Assert.Equal("In progress", view.Resolve(main["Cook"].Id)?.Name);
        Assert.Equal("Ready", view.Resolve(main["Ready"].Id)?.Name);
        Assert.Equal("Done", view.Resolve(main["Done"].Id)?.Name);
        Assert.Null(view.Resolve(null));
        Assert.Null(view.Resolve(Guid.NewGuid()));
    }

    [Fact]
    public async Task Shadow_chain_drops_order_scoped_flags_but_keeps_view_scoped_ones()
    {
        var (_, _, _, shadowId) = await SeedAsync();
        var view = Assert.IsType<OrderStageChainView>(await NewService().GetChainViewAsync(shadowId));
        var ready = view.Stages.Single(s => s.Name == "Ready");

        var flags = view.EffectiveFlags(ready);
        Assert.True(flags.HasFlag(OrderStageFlags.PlaysAudibleSound));
        Assert.False(flags.HasFlag(OrderStageFlags.NotifiesCustomerOnStart));
        Assert.True(view.EffectiveFlags(view.Stages[^1]).HasFlag(OrderStageFlags.IsTerminal));
    }

    [Fact]
    public async Task Unknown_header_returns_null()
    {
        await SeedAsync();
        Assert.Null(await NewService().GetChainViewAsync(Guid.NewGuid()));
    }
}
