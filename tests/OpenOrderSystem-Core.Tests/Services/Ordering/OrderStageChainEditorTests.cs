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

    /// <summary>
    /// Writes a shadow chain straight to the database, bypassing the editor, so it can break the rules. Stages are
    /// linked in the order given, first initial and last terminal.
    /// </summary>
    private async Task<Guid> InsertRawShadowAsync(Guid mainId, params (string Name, Guid Anchor)[] stages)
    {
        await using var db = NewContext();
        var header = new OrderStageHeader { Name = "Raw board", ShadowOfHeaderId = mainId };
        var rows = stages.Select(s => new OrderStage { Name = s.Name, HeaderId = header.Id, ShadowAnchorStageId = s.Anchor }).ToList();
        db.Add(header);
        db.OrderStages.AddRange(rows);
        await db.SaveChangesAsync();

        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].PreviousStageId = i > 0 ? rows[i - 1].Id : null;
            rows[i].NextStageId = i < rows.Count - 1 ? rows[i + 1].Id : null;
        }
        rows[0].Flags |= OrderStageFlags.IsInitial;
        rows[^1].Flags |= OrderStageFlags.IsTerminal;
        await db.SaveChangesAsync();
        return header.Id;
    }

    [Fact]
    public async Task Removing_a_main_stage_an_invalid_shadow_anchors_clears_that_anchor()
    {
        var main = await CreateMainAsync("Received", "Prep", "Ready", "Done");
        // Already broken (anchors out of order), so the editor doesn't protect it.
        var shadowId = await InsertRawShadowAsync(main.Header.Id, ("Late", IdOf(main, "Ready")), ("Early", IdOf(main, "Prep")));

        var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(main.Header.Id, "Pickup", "", null,
            [Stage("Received", IdOf(main, "Received")), Stage("Ready", IdOf(main, "Ready")), Stage("Done", IdOf(main, "Done"))]));

        Assert.True(result.IsSuccess, string.Join(" ", result.Problems.Select(p => p.Message)));
        await using var db = NewContext();
        Assert.Null((await db.OrderStages.SingleAsync(s => s.HeaderId == shadowId && s.Name == "Early")).ShadowAnchorStageId);
        Assert.Equal(IdOf(main, "Ready"), (await db.OrderStages.SingleAsync(s => s.HeaderId == shadowId && s.Name == "Late")).ShadowAnchorStageId);
    }

    [Fact]
    public async Task Reverses_a_whole_chain_in_one_save()
    {
        var view = await CreateMainAsync("A", "B", "C", "D");

        var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(view.Header.Id, "Pickup", "", null,
            new[] { "D", "C", "B", "A" }.Select(n => Stage(n, IdOf(view, n))).ToList()));
        Assert.True(result.IsSuccess, string.Join(" ", result.Problems.Select(p => p.Message)));

        var after = (await NewStageService().GetChainViewAsync(view.Header.Id))!;
        Assert.True(after.IsValid);
        Assert.Equal(["D", "C", "B", "A"], after.Stages.Select(s => s.Name));
        Assert.Equal(IdOf(view, "D"), after.Stages[0].Id);
        Assert.Equal(OrderStageFlags.IsInitial, after.Stages[0].Flags);
        Assert.Equal(OrderStageFlags.IsTerminal, after.Stages[^1].Flags);
    }

    [Fact]
    public async Task Edits_a_shadow_moving_an_anchor_and_refuses_a_bad_one()
    {
        var main = await CreateMainAsync("Received", "Prep", "Ready", "Done");
        var shadow = await CreateShadowAsync(main);
        OrderStageDraft Shadow(string name, string anchor) => Stage(name, IdOf(shadow, name), IdOf(main, anchor));

        // "In progress" now ends at Received, so Prep rolls up into "Ready".
        var moved = await NewEditor().SaveChainAsync(new OrderStageChainDraft(shadow.Header.Id, "Board", "", main.Header.Id,
            [Shadow("In progress", "Received"), Shadow("Ready", "Ready"), Shadow("Done", "Done")]));
        Assert.True(moved.IsSuccess);
        var after = (await NewStageService().GetChainViewAsync(shadow.Header.Id))!;
        Assert.Equal("Ready", after.Resolve(IdOf(main, "Prep"))?.Name);

        var outOfOrder = await NewEditor().SaveChainAsync(new OrderStageChainDraft(shadow.Header.Id, "Board", "", main.Header.Id,
            [Shadow("In progress", "Ready"), Shadow("Ready", "Prep"), Shadow("Done", "Done")]));
        Assert.Equal([Code.AnchorsOutOfOrder], outOfOrder.Problems.Select(p => p.Code));
    }

    [Fact]
    public async Task Drops_draft_fields_that_do_not_apply_to_the_chain_kind()
    {
        var main = await CreateMainAsync("Received", "Done");
        var anchored = await NewEditor().SaveChainAsync(new OrderStageChainDraft(main.Header.Id, "Pickup", "", null,
            [Stage("Received", IdOf(main, "Received"), anchor: Guid.NewGuid(), autoAdvance: 10), Stage("Done", IdOf(main, "Done"))]));
        Assert.True(anchored.IsSuccess);

        var shadow = await NewEditor().SaveChainAsync(new OrderStageChainDraft(null, "Board", "", main.Header.Id,
            [Stage("Waiting", anchor: IdOf(main, "Received"), autoAdvance: 5), Stage("Done", anchor: IdOf(main, "Done"))]));
        Assert.True(shadow.IsSuccess);

        await using var db = NewContext();
        var received = await db.OrderStages.SingleAsync(s => s.Id == IdOf(main, "Received"));
        Assert.Null(received.ShadowAnchorStageId);
        Assert.Equal(10, received.AutoCompleteTime);
        Assert.Null((await db.OrderStages.SingleAsync(s => s.HeaderId == shadow.HeaderId && s.Name == "Waiting")).AutoCompleteTime);
    }

    [Fact]
    public async Task Null_metadata_keeps_it_and_empty_metadata_clears_it()
    {
        var view = await CreateMainAsync("Received", "Done");
        var hue = new Dictionary<string, JsonElement> { ["hue"] = JsonSerializer.SerializeToElement(30) };
        async Task<string?> SaveAsync(IReadOnlyDictionary<string, JsonElement>? metadata)
        {
            var result = await NewEditor().SaveChainAsync(new OrderStageChainDraft(view.Header.Id, "Pickup", "", null,
                [new OrderStageDraft(IdOf(view, "Received"), "Received", Metadata: metadata), Stage("Done", IdOf(view, "Done"))]));
            Assert.True(result.IsSuccess);
            await using var db = NewContext();
            return (await db.OrderStages.SingleAsync(s => s.Id == IdOf(view, "Received"))).MetadataJson;
        }

        Assert.NotNull(await SaveAsync(hue));
        Assert.Contains("hue", await SaveAsync(null));
        Assert.Null(await SaveAsync(new Dictionary<string, JsonElement>()));
    }

    [Fact]
    public async Task Refuses_deleting_a_protected_chain_and_a_blank_chain_name()
    {
        var view = await CreateMainAsync("Received", "Done");
        await using (var db = NewContext())
        {
            (await db.OrderStageHeaders.SingleAsync()).IsProtected = true;
            await db.SaveChangesAsync();
        }

        Assert.Equal([Code.Protected], (await NewEditor().DeleteChainAsync(view.Header.Id)).Problems.Select(p => p.Code));

        var blank = await NewEditor().SaveChainAsync(new OrderStageChainDraft(view.Header.Id, "  ", "", null,
            [Stage("Received", IdOf(view, "Received")), Stage("Done", IdOf(view, "Done"))]));
        Assert.Equal([Code.BlankName], blank.Problems.Select(p => p.Code));
    }

    [Fact]
    public async Task View_of_an_invalid_shadow_reports_problems_and_leaves_uncovered_stages_out()
    {
        var main = await CreateMainAsync("Received", "Prep", "Ready", "Done");
        // Ends at Prep: Ready and Done aren't covered.
        var shadowId = await InsertRawShadowAsync(main.Header.Id, ("New", IdOf(main, "Received")), ("Cooking", IdOf(main, "Prep")));

        var view = (await NewStageService().GetChainViewAsync(shadowId))!;

        Assert.False(view.IsValid);
        Assert.Equal([Code.TerminalNotCovered], view.Problems.Select(p => p.Code));
        Assert.Equal("Cooking", view.Resolve(IdOf(main, "Prep"))?.Name);
        Assert.Null(view.Resolve(IdOf(main, "Ready")));
        Assert.Null(view.Resolve(IdOf(main, "Done")));
        Assert.Equal(2, view.CoveredMainStages.Count);
    }
}
