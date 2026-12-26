using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;
using OpenOrderSystem.Core.Services.Catalog.Dto;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>Storing catalog batches, and applying and ending stored ones.</summary>
public sealed class CatalogBatchStoreTests : CatalogTestBase
{
    private static readonly DateTimeOffset Start = new(2099, 1, 4, 0, 0, 0, TimeSpan.FromHours(-5));

    private Guid _large, _small;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var variants = (await Add(NewProduct("Pizza", NewVariant("Large", 10m), NewVariant("Small", 6m)))).Variants!.ToDictionary(v => v.Name!, v => v.Id!.Value);
        (_large, _small) = (variants["Large"], variants["Small"]);
    }

    private static CatalogBatch Batch(string sections)
    {
        Assert.True(CatalogBatchJson.TryRead($"{{'version':1,{sections}}}".Replace('\'', '"'), out var batch, out var problem), problem?.ToString());
        return batch;
    }

    private static CatalogBatch Price(Guid variant, decimal previous, decimal value) =>
        Batch(FormattableString.Invariant($"'update':[{{'type':'variant','id':'{variant}','values':{{'Price':{{'previous':{previous},'new':{value}}}}}}}]"));

    private Task<CatalogBatchResult> Schedule(CatalogBatch batch, DateTimeOffset? start = null, DateTimeOffset? end = null, string name = "Sale") =>
        Catalog.ScheduleBatch(new(name, batch, start ?? Start, "user-1", end));

    private async Task<Guid> Scheduled(CatalogBatch batch, DateTimeOffset? start = null, DateTimeOffset? end = null) =>
        Ok(await Schedule(batch, start, end)).StoredId!.Value;

    private async Task<StoredCatalogBatchDto> Stored(Guid id) => (await Catalog.GetStoredBatches()).Single(b => b.Id == id);

    private async Task<decimal> LivePrice(Guid variant)
    {
        await using var db = Db();
        return (await db.Variants.SingleAsync(v => v.Id == variant)).Price;
    }

    [Fact]
    public async Task A_batch_is_stored_applied_and_ended()
    {
        var id = await Scheduled(Price(_large, 10, 8), end: Start.AddDays(7));
        var stored = await Stored(id);
        Assert.Equal(("Sale", CatalogBatchStatus.Scheduled, "user-1"), (stored.Name, stored.Status, stored.CreatedById));
        Assert.Equal((Start, TimeSpan.Zero, TimeSpan.Zero), (stored.StartUtc, stored.StartUtc.Offset, stored.EndUtc!.Value.Offset));
        Assert.Equal(_large, (await Catalog.GetStoredBatchContent(id))!.Update!.Single().Id);
        Assert.Equal(10m, await LivePrice(_large));

        Ok(await Catalog.ApplyStoredBatch(id));
        stored = await Stored(id);
        Assert.Equal((CatalogBatchStatus.Applied, 8m), (stored.Status, await LivePrice(_large)));
        Assert.NotNull(stored.AppliedUtc);

        Ok(await Catalog.EndStoredBatch(id));
        stored = await Stored(id);
        Assert.Equal((CatalogBatchStatus.Ended, 10m), (stored.Status, await LivePrice(_large)));
        Assert.NotNull(stored.EndedUtc);
        Assert.Empty(stored.Problems);
    }

    [Fact]
    public async Task A_batch_only_runs_once()
    {
        var id = await Scheduled(Price(_large, 10, 8));
        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.EndStoredBatch(id)).Status);
        Ok(await Catalog.ApplyStoredBatch(id));
        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.ApplyStoredBatch(id)).Status);
        Assert.Equal(CatalogBatchStatus.Applied, (await Stored(id)).Status);

        Ok(await Catalog.EndStoredBatch(id));
        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.EndStoredBatch(id)).Status);
        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.ApplyStoredBatch(Guid.NewGuid())).Status);
        Assert.Null(await Catalog.GetStoredBatchContent(Guid.NewGuid()));
    }

    [Fact]
    public async Task A_batch_that_no_longer_matches_fails_and_says_why()
    {
        var id = await Scheduled(Price(_large, 10, 8));
        Ok(await Catalog.ApplyBatch(Price(_large, 10, 12)));

        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.ApplyStoredBatch(id)).Status);
        var stored = await Stored(id);
        Assert.Equal(CatalogBatchStatus.Failed, stored.Status);
        Assert.Equal("update[0].values.Price", Assert.Single(stored.Problems).Path);
        Assert.Equal(12m, await LivePrice(_large));
    }

    [Fact]
    public async Task Ending_a_batch_records_what_it_left_alone()
    {
        var id = await Scheduled(Price(_large, 10, 8));
        Ok(await Catalog.ApplyStoredBatch(id));
        Ok(await Catalog.ApplyBatch(Price(_large, 8, 12)));

        Assert.Single(Ok(await Catalog.EndStoredBatch(id)).Skipped);
        var stored = await Stored(id);
        Assert.Equal(CatalogBatchStatus.Ended, stored.Status);
        Assert.Equal("update[0].values.Price", Assert.Single(stored.Problems).Path);
    }

    [Fact]
    public async Task Canceling_calls_off_a_waiting_batch_and_undoes_a_running_one()
    {
        var waiting = await Scheduled(Price(_large, 10, 8));
        Ok(await Catalog.CancelStoredBatch(waiting));
        Assert.Equal(CatalogBatchStatus.Canceled, (await Stored(waiting)).Status);
        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.ApplyStoredBatch(waiting)).Status);
        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.CancelStoredBatch(waiting)).Status);

        var running = await Scheduled(Price(_large, 10, 8));
        Ok(await Catalog.ApplyStoredBatch(running));
        Ok(await Catalog.CancelStoredBatch(running));
        Assert.Equal((CatalogBatchStatus.Ended, 10m), ((await Stored(running)).Status, await LivePrice(_large)));
    }

    [Fact]
    public async Task Only_problems_with_adds_stop_a_batch_from_being_scheduled()
    {
        var later = Ok(await Schedule(Price(_large, 12, 8)));
        Assert.Equal("update[0].values.Price", Assert.Single(later.Warnings).Path);

        var add = await Schedule(Batch($"'add':[{{'type':'productOption','productId':'{Guid.NewGuid()}','optionId':'{Guid.NewGuid()}'}}]"));
        Assert.Equal(CatalogResultStatus.Conflict, add.Status);
        Assert.Equal(CatalogResultStatus.ValidationError, (await Schedule(Batch("'update':[]"))).Status);
        Assert.Single(await Catalog.GetStoredBatches());
    }

    [Fact]
    public async Task A_schedule_needs_a_name_and_an_end_after_its_start()
    {
        var batch = Price(_large, 10, 8);
        Assert.Equal(CatalogResultStatus.ValidationError, (await Schedule(batch, name: " ")).Status);
        Assert.Equal(CatalogResultStatus.ValidationError, (await Schedule(batch, name: new string('a', 101))).Status);
        Assert.Equal(CatalogResultStatus.ValidationError, (await Schedule(batch, end: Start)).Status);
        Assert.Equal(CatalogResultStatus.ValidationError, (await Schedule(batch, DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-1))).Status);
        Assert.Empty(await Catalog.GetStoredBatches());
    }

    [Fact]
    public async Task Two_sales_cant_overlap_on_the_same_variant()
    {
        var first = await Scheduled(Price(_large, 10, 8), end: Start.AddDays(7));

        Assert.Equal(CatalogResultStatus.Conflict, (await Schedule(Price(_large, 10, 9), Start.AddDays(6), Start.AddDays(9))).Status);
        await Scheduled(Price(_small, 6, 5), end: Start.AddDays(7));             // another variant
        await Scheduled(Price(_large, 10, 9), Start.AddDays(7), Start.AddDays(9)); // right after it
        await Scheduled(Price(_large, 10, 11), Start.AddDays(1));                 // a price change that stays

        Ok(await Catalog.CancelStoredBatch(first));
        await Scheduled(Price(_large, 10, 9), end: Start.AddDays(7));
    }

    [Fact]
    public async Task Batches_are_listed_by_start_and_status()
    {
        var second = await Scheduled(Price(_large, 10, 8), Start.AddDays(1));
        var first = await Scheduled(Price(_small, 6, 5));
        Assert.Equal([first, second], (await Catalog.GetStoredBatches()).Select(b => b.Id));

        Ok(await Catalog.ApplyStoredBatch(second));
        Assert.Equal([first], (await Catalog.GetStoredBatches(CatalogBatchStatus.Scheduled)).Select(b => b.Id));
        Assert.Equal([first, second], (await Catalog.GetStoredBatches(CatalogBatchStatus.Applied, CatalogBatchStatus.Scheduled)).Select(b => b.Id));
    }
}
