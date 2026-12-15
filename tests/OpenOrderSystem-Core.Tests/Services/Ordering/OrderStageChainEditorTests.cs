using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Ordering.Stages;
using Code = OpenOrderSystem.Core.Services.Ordering.Stages.OrderStageChainProblemCode;

namespace OpenOrderSystem.Core.Tests.Services.Ordering;

public sealed class OrderStageChainEditorTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private DbContextOptions<SqliteOosDbContext> _options = null!;

    public async Task InitializeAsync()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options;
        await using var db = NewContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        _connection.Dispose();
        return Task.CompletedTask;
    }

    private SqliteOosDbContext NewContext() => new(_options);

    private sealed class Factory(Func<SqliteOosDbContext> create) : IDbContextFactory<OosDbContext>
    {
        public OosDbContext CreateDbContext() => create();
    }

    private OrderStageChainEditor NewEditor() => new(new Factory(NewContext), NullLogger<OrderStageChainEditor>.Instance);

    private OrderStageService NewStageService() => new(new Factory(NewContext), null!, NullLogger<OrderStageService>.Instance);

    private static OrderStageDraft Stage(string name, Guid? id = null, Guid? anchor = null, decimal? autoAdvance = null)
        => new(id, name, AutoCompleteTime: autoAdvance, ShadowAnchorStageId: anchor);

    private async Task<OrderStageChainView> CreateMainAsync(params string[] names)
    {
        var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(null, "Pickup", "", null, names.Select(n => Stage(n)).ToList()));
        Assert.True(result.IsSuccess, string.Join(" ", result.Problems.Select(p => p.Message)));
        return (await NewStageService().GetChainViewAsync(result.HeaderId!.Value))!;
    }

    private static Guid IdOf(OrderStageChainView view, string name) => view.Stages.Single(s => s.Name == name).Id;

    [Fact]
    public async Task Creates_a_valid_chain_with_links_and_ends_from_list_order()
    {
        var view = await CreateMainAsync("Received", "Prep", "Ready", "Done");

        Assert.True(view.IsValid);
        Assert.Equal(["Received", "Prep", "Ready", "Done"], view.Stages.Select(s => s.Name));
        Assert.True(view.Stages[0].Flags.HasFlag(OrderStageFlags.IsInitial));
        Assert.True(view.Stages[^1].Flags.HasFlag(OrderStageFlags.IsTerminal));
        Assert.All(view.Stages.Skip(1).SkipLast(1), s => Assert.False(s.Flags.HasFlag(OrderStageFlags.IsInitial) || s.Flags.HasFlag(OrderStageFlags.IsTerminal)));
    }

    [Fact]
    public async Task Structural_flags_in_the_draft_are_ignored()
    {
        var draft = new OrderStageChainDraft(null, "Pickup", "", null,
        [
            new OrderStageDraft(null, "A", Flags: OrderStageFlags.IsTerminal | OrderStageFlags.PrintsOrderTicket),
            new OrderStageDraft(null, "B", Flags: OrderStageFlags.IsInitial)
        ]);
        var result = await NewEditor().SaveChainAsync(draft);
        var view = (await NewStageService().GetChainViewAsync(result.HeaderId!.Value))!;

        Assert.Equal(OrderStageFlags.IsInitial | OrderStageFlags.PrintsOrderTicket, view.Stages[0].Flags);
        Assert.Equal(OrderStageFlags.IsTerminal, view.Stages[1].Flags);
    }

    [Fact]
    public async Task Refuses_a_chain_that_breaks_the_rules_and_saves_nothing()
    {
        var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(null, "Pickup", "", null,
            new[] { "1", "2", "3", "4", "5", "6", "7" }.Select(n => Stage(n)).ToList()));

        Assert.Equal(OrderStageChainEditStatus.Invalid, result.Status);
        Assert.Contains(result.Problems, p => p.Code == Code.TooManyStages);
        await using var db = NewContext();
        Assert.Empty(await db.OrderStageHeaders.ToListAsync());
        Assert.Empty(await db.OrderStages.ToListAsync());
    }

    [Fact]
    public async Task Replaces_stages_reordering_adding_and_removing()
    {
        var view = await CreateMainAsync("Received", "Prep", "Ready", "Done");
        var hue = new Dictionary<string, JsonElement> { ["hue"] = JsonSerializer.SerializeToElement(120) };

        var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(view.Header.Id, "Pickup 2", "Renamed", null,
        [
            Stage("Received", IdOf(view, "Received")),
            new OrderStageDraft(IdOf(view, "Ready"), "Ready", Metadata: hue),
            Stage("Bagged"),
            Stage("Done", IdOf(view, "Done"))
        ]));
        Assert.True(result.IsSuccess);

        var after = (await NewStageService().GetChainViewAsync(view.Header.Id))!;
        Assert.True(after.IsValid);
        Assert.Equal("Pickup 2", after.Header.Name);
        Assert.Equal(["Received", "Ready", "Bagged", "Done"], after.Stages.Select(s => s.Name));
        Assert.Equal(120, after.Stages[1].Metadata["hue"].GetInt32());
        await using var db = NewContext();
        Assert.Equal(4, await db.OrderStages.CountAsync());
    }

    [Fact]
    public async Task Refuses_a_stage_from_another_chain_or_listed_twice()
    {
        var view = await CreateMainAsync("Received", "Done");
        var other = await CreateMainAsync("A", "B");
        var received = IdOf(view, "Received");

        var foreign = await NewEditor().SaveChainAsync(new OrderStageChainDraft(view.Header.Id, "Pickup", "", null,
            [Stage("Received", received), Stage("A", IdOf(other, "A"))]));
        Assert.Contains(foreign.Problems, p => p.Code == Code.InvalidDraft);

        var twice = await NewEditor().SaveChainAsync(new OrderStageChainDraft(view.Header.Id, "Pickup", "", null,
            [Stage("Received", received), Stage("Again", received)]));
        Assert.Contains(twice.Problems, p => p.Code == Code.InvalidDraft);
    }

    [Fact]
    public async Task Chain_can_not_change_between_main_and_shadow()
    {
        var main = await CreateMainAsync("Received", "Done");
        var other = await CreateMainAsync("A", "B");

        var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(other.Header.Id, "B", "", main.Header.Id,
            [Stage("A", IdOf(other, "A"), IdOf(main, "Received")), Stage("B", IdOf(other, "B"), IdOf(main, "Done"))]));
        Assert.Equal([Code.InvalidDraft], result.Problems.Select(p => p.Code));
    }

    [Fact]
    public async Task Refuses_to_remove_a_stage_with_orders_on_it_or_queued_for_it()
    {
        var view = await CreateMainAsync("Received", "Prep", "Ready", "Done");
        await using (var db = NewContext())
        {
            var active = new OrderHeader { OrderNumber = 1, OrderOrigin = "test", CurrentStageId = IdOf(view, "Prep") };
            var queued = new OrderHeader { OrderNumber = 2, OrderOrigin = "test", Flags = OrderHeaderFlags.IsQueued };
            db.Orders.AddRange(active, queued);
            db.OrderQueue.Add(new OrderQueue { OrderHeader = queued, EntryStageId = IdOf(view, "Received"), ScheduledFor = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(view.Header.Id, "Pickup", "", null,
            [Stage("Ready", IdOf(view, "Ready")), Stage("Done", IdOf(view, "Done"))]));

        Assert.Equal(OrderStageChainEditStatus.Invalid, result.Status);
        Assert.Equal(2, result.Problems.Count(p => p.Code == Code.StageInUse));
    }

    [Fact]
    public async Task Refuses_to_remove_a_protected_stage()
    {
        var view = await CreateMainAsync("Received", "Prep", "Done");
        await using (var db = NewContext())
        {
            (await db.OrderStages.SingleAsync(s => s.Name == "Prep")).IsProtected = true;
            await db.SaveChangesAsync();
        }

        var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(view.Header.Id, "Pickup", "", null,
            [Stage("Received", IdOf(view, "Received")), Stage("Done", IdOf(view, "Done"))]));
        Assert.Equal([Code.Protected], result.Problems.Select(p => p.Code));
    }

    private async Task<OrderStageChainView> CreateShadowAsync(OrderStageChainView main)
    {
        var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(null, "Board", "", main.Header.Id,
        [
            Stage("In progress", anchor: IdOf(main, "Prep")),
            Stage("Ready", anchor: IdOf(main, "Ready")),
            Stage("Done", anchor: IdOf(main, "Done"))
        ]));
        Assert.True(result.IsSuccess, string.Join(" ", result.Problems.Select(p => p.Message)));
        return (await NewStageService().GetChainViewAsync(result.HeaderId!.Value))!;
    }

    [Fact]
    public async Task Creates_a_valid_shadow_that_rolls_up_its_main_chain()
    {
        var main = await CreateMainAsync("Received", "Prep", "Ready", "Done");
        var shadow = await CreateShadowAsync(main);

        Assert.True(shadow.IsValid);
        Assert.Equal("In progress", shadow.Resolve(IdOf(main, "Received"))?.Name);
        Assert.Equal("In progress", shadow.Resolve(IdOf(main, "Prep"))?.Name);
        Assert.Equal("Ready", shadow.Resolve(IdOf(main, "Ready"))?.Name);
    }

    [Fact]
    public async Task Refuses_a_main_chain_change_that_breaks_a_shadow()
    {
        var main = await CreateMainAsync("Received", "Prep", "Ready", "Done");
        await CreateShadowAsync(main);

        // Dropping Prep removes the shadow's "In progress" anchor.
        var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(main.Header.Id, "Pickup", "", null,
            [Stage("Received", IdOf(main, "Received")), Stage("Ready", IdOf(main, "Ready")), Stage("Done", IdOf(main, "Done"))]));
        Assert.Equal([Code.BreaksShadow], result.Problems.Select(p => p.Code));

        // A change the shadow survives is fine.
        var ok = await NewEditor().SaveChainAsync(new OrderStageChainDraft(main.Header.Id, "Pickup", "", null,
        [
            Stage("Received", IdOf(main, "Received")), Stage("Prep", IdOf(main, "Prep")), Stage("Cook"),
            Stage("Ready", IdOf(main, "Ready")), Stage("Done", IdOf(main, "Done"))
        ]));
        Assert.True(ok.IsSuccess);
    }

    [Fact]
    public async Task Delete_refuses_a_main_chain_with_shadows_then_deletes_in_order()
    {
        var main = await CreateMainAsync("Received", "Prep", "Ready", "Done");
        var shadow = await CreateShadowAsync(main);

        var refused = await NewEditor().DeleteChainAsync(main.Header.Id);
        Assert.Equal([Code.BreaksShadow], refused.Problems.Select(p => p.Code));

        Assert.True((await NewEditor().DeleteChainAsync(shadow.Header.Id)).IsSuccess);
        Assert.True((await NewEditor().DeleteChainAsync(main.Header.Id)).IsSuccess);
        await using var db = NewContext();
        Assert.Empty(await db.OrderStageHeaders.ToListAsync());
        Assert.Empty(await db.OrderStages.ToListAsync());
    }

    [Fact]
    public async Task Delete_refuses_a_chain_with_orders_and_unknown_chains()
    {
        var main = await CreateMainAsync("Received", "Done");
        await using (var db = NewContext())
        {
            db.Orders.Add(new OrderHeader { OrderNumber = 1, OrderOrigin = "test", CurrentStageId = IdOf(main, "Done"), Flags = OrderHeaderFlags.IsFulfilled });
            await db.SaveChangesAsync();
        }

        Assert.Equal([Code.StageInUse], (await NewEditor().DeleteChainAsync(main.Header.Id)).Problems.Select(p => p.Code));
        Assert.Equal(OrderStageChainEditStatus.NotFound, (await NewEditor().DeleteChainAsync(Guid.NewGuid())).Status);
    }
}
