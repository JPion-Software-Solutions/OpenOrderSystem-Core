using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Catalog.Tags;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>Applying catalog batches to a real database, and undoing them.</summary>
public sealed class CatalogBatchApplyTests : CatalogTestBase
{
    private static CatalogBatch Batch(string sections)
    {
        Assert.True(CatalogBatchJson.TryRead($"{{'version':1,{sections}}}".Replace('\'', '"'), out var batch, out var problem), problem?.ToString());
        return batch;
    }

    private async Task<CatalogBatchResult> Apply(string sections)
    {
        var result = await Catalog.ApplyBatch(Batch(sections));
        Assert.True(result.IsSuccess, $"{result.Status}: {result.Message} {string.Join("; ", result.Problems)}");
        return result;
    }

    /// <summary>Undoes a batch after writing and reading it, since a real one is stored in between.</summary>
    private async Task<IReadOnlyList<CatalogBatchProblem>> Undo(CatalogBatchResult applied)
    {
        Assert.True(CatalogBatchJson.TryRead(CatalogBatchJson.Write(applied.Undo!), out var undo, out var problem), problem?.ToString());
        var result = await Catalog.UndoBatch(undo);
        Assert.True(result.IsSuccess, $"{result.Status}: {result.Message} {string.Join("; ", result.Problems)}");
        return result.Skipped;
    }

    /// <summary>Applying has to fail for exactly these reasons and leave the catalog alone.</summary>
    private async Task Refused(string sections, params string[] paths)
    {
        var before = await Dump();
        var result = await Catalog.ApplyBatch(Batch(sections));
        Assert.Equal(CatalogResultStatus.Conflict, result.Status);
        Assert.Equal(paths, result.Problems.Select(p => p.Path));
        Assert.Null(result.Undo);
        Assert.Equal(before, await Dump());
    }

    /// <summary>Everything a batch can change.</summary>
    private async Task<string> Dump()
    {
        await using var db = Db();
        string Status(ICatalogEntry e) => $"{e.HiddenUntilUtc:O}|{e.InternalUntilUtc:O}|{(e as ICatalogItem)?.OutOfStockUntilUtc:O}|{e.IsArchived}";
        string TagsOf(IEnumerable<CatalogTag> tags) => string.Join(",", tags.OrderBy(t => t.Key).Select(t => t.Key + "=" + t.ValueJson));
        var products = await db.Products.AsNoTracking().ToListAsync();
        var rows = (await db.ProductGroups.AsNoTracking().ToListAsync())
            .Select(g => $"{g.Id} {g.Name}|{g.Description}|{g.ParentId}|{g.SortPriority}|{Status(g)}")
            .Concat((await db.OptionGroups.AsNoTracking().ToListAsync())
                .Select(g => $"{g.Id} {g.Name}|{g.Description}|{g.ParentId}|{g.SortPriority}|{g.MaxSelections}"))
            .Concat(products
                .Select(p => $"{p.Id} {p.Name}|{p.Description}|{p.Keywords}|{p.CoverMediaId}|{p.AlbumId}|{p.GroupId}|{p.MetadataJson}|{Status(p)}|{TagsOf(p.Tags)}"))
            .Concat((await db.Variants.AsNoTracking().ToListAsync())
                .Select(v => $"{v.Id} {v.ProductId}|{v.Name}|{v.Price:0.00}|{v.StrikePrice:0.00}|{v.Cost:0.00}|{v.Sku}|{v.BarcodeJson}|{v.GroupId}|{v.MetadataJson}|{Status(v)}|{TagsOf(v.Tags)}"))
            .Concat((await db.Options.AsNoTracking().ToListAsync())
                .Select(o => $"{o.Id} {o.Name}|{o.PriceDelta:0.00}|{o.GroupId}|{o.MetadataJson}|{Status(o)}|{TagsOf(o.Tags)}"))
            .Concat((await db.ProductOptions.AsNoTracking().ToListAsync())
                .Select(l => $"{l.ProductId}+{l.OptionId} {l.DefaultState}|{l.PriceDeltaOverride:0.00}"));
        return string.Join("\n", rows.Order(StringComparer.Ordinal));
    }

    private const string Bread = "{'type':'optionGroup','key':'bread','values':{'Name':{'new':'Bread'},'SortPriority':{'new':10},'MaxSelections':{'new':1}}}";

    [Fact]
    public async Task An_option_group_is_added_filled_and_undone()
    {
        var bun = await AddOption("Bun");
        var before = await Dump();

        var applied = await Apply($"'update':[{{'type':'option','id':'{bun}','relations':{{'GroupKey':'bread'}}}}],'add':[{Bread}]");

        var group = Assert.Single(Ok(await Catalog.ListGroups(CatalogGroupType.Option)).Results);
        Assert.Equal(("Bread", 10, 1), (group.Name, group.SortPriority, group.MaxSelections));
        Assert.Equal(group.Id, (await Row<Option>(bun)).GroupId);
        Assert.Empty(await Undo(applied));
        Assert.Equal(before, await Dump());
    }

    [Fact]
    public async Task An_option_group_can_be_updated_and_put_back()
    {
        var id = Ok(await Catalog.AddGroup(NewGroup("Bread") with { MaxSelections = 1 }, CatalogGroupType.Option)).Results.Single().Id;
        var before = await Dump();

        await Refused($"'update':[{{'type':'optionGroup','id':'{id}','values':{{'MaxSelections':{{'previous':2,'new':3}}}}}}]", "update[0].values.MaxSelections");
        var applied = await Apply($"'update':[{{'type':'optionGroup','id':'{id}','values':{{'MaxSelections':{{'previous':1,'new':null}},'Description':{{'previous':null,'new':'Pick any'}}}}}}]");

        Assert.Null(Ok(await Catalog.ListGroups(CatalogGroupType.Option)).Results.Single().MaxSelections);
        Assert.Empty(await Undo(applied));
        Assert.Equal(before, await Dump());
    }

    [Fact]
    public async Task Undoing_keeps_an_option_group_that_got_other_options()
    {
        var applied = await Apply($"'add':[{Bread}]");
        var other = Ok(await Catalog.AddOption(new CatalogOptionDto(null, applied.AddedIds["bread"], "Rye", 0m))).Results.Single().Id!.Value;

        Assert.Equal("remove[0]", Assert.Single(await Undo(applied)).Path);

        Assert.Equal(applied.AddedIds["bread"], (await Row<Option>(other)).GroupId);
    }

    [Fact]
    public async Task Undoing_removes_an_option_group_whose_own_options_go_to_the_trash()
    {
        var applied = await Apply($"'add':[{{'type':'option','key':'rye','relations':{{'GroupKey':'bread'}},'values':{{'Name':{{'new':'Rye'}}}}}},{Bread}]");

        Assert.Empty(await Undo(applied));

        Assert.Empty(Ok(await Catalog.ListGroups(CatalogGroupType.Option)).Results);
        var rye = await Row<Option>(applied.AddedIds["rye"]);
        Assert.NotNull(rye.ArchivedUtc);
        Assert.Null(rye.GroupId);
    }

    private async Task<T> Row<T>(Guid id) where T : class, ICatalogEntry
    {
        await using var db = Db();
        return await db.Set<T>().AsNoTracking().SingleAsync(e => e.Id == id);
    }

    private async Task<int> Snapshots(Guid product)
    {
        await using var db = Db();
        return await db.ProductSnapshots.CountAsync(s => s.ProductId == product);
    }

    private static string Price(Guid variant, decimal previous, decimal value) =>
        FormattableString.Invariant($"{{'type':'variant','id':'{variant}','values':{{'Price':{{'previous':{previous},'new':{value}}}}}}}");

    private static string Remove(string type, Guid id) => $"{{'type':'{type}','id':'{id}'}}";

    private static string Restore(string type, Guid id, string status = "") =>
        $"{{'type':'{type}','id':'{id}','values':{{'IsArchived':{{'previous':true,'new':false}}}}{status}}}";

    // ---- The whole thing ----

    [Fact]
    public async Task A_batch_applies_everything_and_undoing_it_puts_everything_back()
    {
        var food = await AddCategory("Food");
        var old = await AddCategory("Old");
        var bacon = await AddOption("Bacon");
        var ranch = await AddOption("Ranch");
        var pizza = await Add(NewProduct("Pizza", NewVariant("Large", 10.99m, "P-L")) with
        {
            Description = "Round", CatalogProductGroup = ById(food),
            Options = [new(null, bacon, ProductOptionDefaultState.Included, 1.5m), new(null, ranch, null, null)],
            Tags = [new("test.badge", JsonSerializer.SerializeToElement("Hot"))],
            Metadata = new Dictionary<string, JsonElement> { ["spice.level"] = JsonSerializer.SerializeToElement("mild") }
        });
        Guid pizzaId = pizza.Id!.Value, large = pizza.Variants!.Single().Id!.Value;
        var salad = (await Add(NewProduct("Salad") with { CatalogProductGroup = ById(old) })).Id!.Value;
        Ok(await Catalog.SetStatus(CatalogItemType.Product, salad, CatalogStatus.InternalOnly, ICatalogEntry.Permanent));
        var pie = (await Add(NewProduct("Pie"))).Id!.Value;
        Ok(await Catalog.ArchiveProduct(pie));
        var before = await Dump();

        var result = await Apply($@"
            'update':[
              {{'type':'product','id':'{pizzaId}','relations':{{'GroupKey':'holiday'}},
                'values':{{'Description':{{'previous':'Round','new':null}}}},
                'status':{{'OutOfStock':{{'previous':null,'new':'2099-01-04T00:00:00-05:00'}}}},
                'metadata':{{'spice.level':{{'previous':'mild','new':'hot'}},'nutrition.calories':{{'previous':null,'new':900}}}},
                'tags':{{'test.badge':{{'previous':{{'value':'Hot'}},'new':null}},
                  'core.promoted_offer':{{'previous':null,'new':{{'value':[{{'type':'variant','key':'cider-l'}},{{'type':'option','id':'{bacon}'}}]}}}}}}}},
              {{'type':'variant','id':'{large}','values':{{'Price':{{'previous':10.99,'new':8.99}},'StrikePrice':{{'previous':null,'new':10.99}},
                'Barcode':{{'previous':null,'new':{{'symbology':'EAN13','code':'123'}}}}}}}},
              {{'type':'productOption','productId':'{pizzaId}','optionId':'{bacon}','values':{{'DefaultState':{{'previous':'Included','new':'Optional'}},'PriceDeltaOverride':{{'previous':1.50,'new':null}}}}}},
              {{'type':'option','id':'{bacon}','values':{{'PriceDelta':{{'previous':1,'new':2}}}}}},
              {{'type':'category','id':'{food}','values':{{'SortPriority':{{'previous':0,'new':5}},'Description':{{'previous':null,'new':'Eat'}}}}}},
              {Restore("product", pie)}
            ],
            'add':[
              {{'type':'product','key':'cider','relations':{{'GroupKey':'holiday'}},'values':{{'Name':{{'new':'Cider'}}}},
                'status':{{'InternalOnly':{{'new':'permanent'}},'Hidden':{{'new':'2020-01-01T00:00:00Z'}}}},'tags':{{'core.highlighted':{{'new':{{}}}}}},
                'variants':[{{'key':'cider-l','values':{{'Name':{{'new':'Large'}},'Price':{{'new':4}},'Sku':{{'new':'C-L'}}}}}}],
                'options':[{{'optionId':'{bacon}'}},{{'relations':{{'OptionKey':'drizzle'}},'values':{{'DefaultState':{{'new':'Included'}}}}}}]}},
              {{'type':'option','key':'drizzle','values':{{'Name':{{'new':'Drizzle'}},'PriceDelta':{{'new':0.75}}}}}},
              {{'type':'category','key':'holiday','relations':{{'ParentKey':'seasonal'}},'values':{{'Name':{{'new':'Holiday'}}}}}},
              {{'type':'category','key':'seasonal','values':{{'Name':{{'new':'Seasonal'}}}}}},
              {{'type':'variant','productId':'{pizzaId}','values':{{'Name':{{'new':'Small'}},'Price':{{'new':6}}}}}},
              {{'type':'productOption','productId':'{pizzaId}','relations':{{'OptionKey':'drizzle'}}}}
            ],
            'remove':[{Remove("category", old)},{Remove("product", salad)},{{'type':'productOption','productId':'{pizzaId}','optionId':'{ranch}'}}]");

        var ids = result.AddedIds;
        Assert.Equal(["cider", "cider-l", "drizzle", "holiday", "seasonal"], ids.Keys.Order());
        var after = Ok(await Catalog.FindProduct(pizzaId, Everything)).Results.Single();
        Assert.Equal((ids["holiday"], null), (after.CatalogProductGroup!.Id!.Value, after.Description));
        Assert.Equal(new DateTimeOffset(2099, 1, 4, 5, 0, 0, TimeSpan.Zero), after.Status!.OutOfStock!.Until);
        Assert.Equal(("hot", 900), (after.Metadata!["spice.level"].GetString(), after.Metadata["nutrition.calories"].GetInt32()));
        var offer = Assert.Single(after.Tags!);
        Assert.Equal([new CatalogItemRef(CatalogItemType.Variant, ids["cider-l"]), new(CatalogItemType.Option, bacon)], CatalogTagValues.ToItems(offer.Value!.Value)!);
        Assert.Equal([("Large", 8.99m), ("Small", 6m)], after.Variants!.Select(v => (v.Name!, v.Price!.Value)).Order());
        Assert.Equal(new[] { bacon, ids["drizzle"] }.Order(), after.Options!.Select(o => o.OptionId!.Value).Order());
        Assert.Equal((ProductOptionDefaultState.Optional, 2m), after.Options!.Where(o => o.OptionId == bacon).Select(o => (o.DefaultState!.Value, o.EffectivePriceDelta!.Value)).Single());

        var cider = Ok(await Catalog.FindProduct(ids["cider"], Everything)).Results.Single();
        Assert.Null(cider.Status!.Hidden); // the date had passed
        Assert.True(cider.Status.InternalOnly!.IsPermanent);
        Assert.Equal((1, 2), (cider.Variants!.Count, cider.Options!.Count));
        Assert.Equal(ids["seasonal"], (await Row<ProductGroup>(ids["holiday"])).ParentId);
        var restored = await Row<Product>(pie);
        Assert.Equal((null, ICatalogEntry.Permanent), (restored.ArchivedUtc, restored.HiddenUntilUtc));
        Assert.NotNull((await Row<Product>(salad)).ArchivedUtc);
        Assert.NotNull((await Row<ProductGroup>(old)).ArchivedUtc);
        Assert.Equal((2, 1), (await Snapshots(pizzaId), await Snapshots(ids["cider"])));

        Assert.Empty(await Undo(result));

        // What it added is in the trash now, and everything else is as it was.
        var now = (await Dump()).Split('\n').Where(row => !ids.Values.Any(id => row.StartsWith(id.ToString()) || row.Contains(ids["cider"].ToString())) && !row.Contains("|Small|"));
        Assert.Equal(before.Split('\n'), now);
        foreach (var id in new[] { "seasonal", "holiday" }) Assert.NotNull((await Row<ProductGroup>(ids[id])).ArchivedUtc);
        Assert.NotNull((await Row<Product>(ids["cider"])).ArchivedUtc);
        Assert.NotNull((await Row<Option>(ids["drizzle"])).ArchivedUtc);
        Assert.Equal(3, await Snapshots(pizzaId));
    }

    [Fact]
    public async Task Checking_a_batch_changes_nothing()
    {
        var variant = (await Add(NewProduct("Pizza", NewVariant("Large", 10m)))).Variants!.Single().Id!.Value;
        var before = await Dump();

        var good = await Catalog.CheckBatch(Batch($"'update':[{Price(variant, 10, 8)}],'add':[{{'type':'category','key':'a','values':{{'Name':{{'new':'A'}}}}}}]"));
        Assert.True(good.IsSuccess, good.Message);
        Assert.Null(good.Undo);
        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.CheckBatch(Batch($"'update':[{Price(variant, 9, 8)}]"))).Status);
        Assert.Equal(before, await Dump());
    }

    [Fact]
    public async Task An_invalid_batch_is_refused_before_looking_at_the_catalog()
    {
        var result = await Catalog.ApplyBatch(Batch("'update':[{'type':'product'}]"));
        Assert.Equal(CatalogResultStatus.ValidationError, result.Status);
        Assert.NotEmpty(result.Problems);
    }

    // ---- Conflicts ----

    [Fact]
    public async Task One_mismatch_refuses_the_whole_batch_and_every_problem_is_listed()
    {
        var product = await Add(NewProduct("Pizza", NewVariant("Large", 10m), NewVariant("Small", 6m)));
        var ids = product.Variants!.ToDictionary(v => v.Name!, v => v.Id!.Value);
        await Refused($@"'update':[{Price(ids["Large"], 10, 8)},{Price(ids["Small"], 7, 5)},
            {{'type':'product','id':'{product.Id}','status':{{'Hidden':{{'previous':'permanent','new':null}}}},'tags':{{'core.highlighted':{{'previous':{{}},'new':null}}}},'metadata':{{'a.b':{{'previous':1,'new':2}}}}}},
            {{'type':'option','id':'{Guid.NewGuid()}','values':{{'PriceDelta':{{'previous':1,'new':2}}}}}}]",
            "update[1].values.Price", "update[2].status.Hidden", "update[2].metadata.a.b", "update[2].tags.core.highlighted", "update[3]");
    }

    [Fact]
    public async Task Things_in_the_trash_cant_be_used()
    {
        var category = await AddCategory("Gone");
        var option = await AddOption("Gone");
        var product = await Add(NewProduct("Gone", NewVariant("Large", 10m)));
        var live = (await Add(NewProduct("Live"))).Id!.Value;
        Ok(await Catalog.ArchiveProductGroup(category));
        Ok(await Catalog.ArchiveOption(option));
        Ok(await Catalog.ArchiveProduct(product.Id!.Value));

        await Refused($"'update':[{{'type':'product','id':'{product.Id}','values':{{'Name':{{'previous':'Gone','new':'x'}}}}}}]", "update[0]");
        await Refused($"'update':[{Price(product.Variants!.Single().Id!.Value, 10, 8)}]", "update[0]");
        await Refused($"'update':[{{'type':'product','id':'{live}','values':{{'GroupId':{{'previous':null,'new':'{category}'}}}}}}]", "update[0]");
        await Refused($"'add':[{{'type':'productOption','productId':'{live}','optionId':'{option}'}}]", "add[0]");
        await Refused($"'remove':[{Remove("product", product.Id.Value)}]", "remove[0]");
        await Refused($"'update':[{Restore("product", live)}]", "update[0].values.IsArchived");
    }

    [Fact]
    public async Task Missing_references_are_refused()
    {
        var product = (await Add(NewProduct("Pizza"))).Id!.Value;
        var nothing = Guid.NewGuid();
        await Refused($@"'update':[{{'type':'product','id':'{product}','values':{{'CoverMediaId':{{'previous':null,'new':'{nothing}'}}}}}}],
            'add':[{{'type':'variant','productId':'{product}','values':{{'Name':{{'new':'a'}},'Price':{{'new':1}},'GroupId':{{'new':'{nothing}'}}}}}},
                   {{'type':'variant','productId':'{nothing}','values':{{'Name':{{'new':'a'}},'Price':{{'new':1}}}}}},
                   {{'type':'option','values':{{'Name':{{'new':'a'}},'GroupId':{{'new':'{nothing}'}}}}}},
                   {{'type':'productOption','productId':'{product}','optionId':'{nothing}'}}]",
            "add[0].values.GroupId", "add[2].values.GroupId", "add[3]", "update[0].values.CoverMediaId", "add[1]");
        await Refused($"'update':[{{'type':'product','id':'{product}','tags':{{'core.promoted_offer':{{'previous':null,'new':{{'value':[{{'type':'product','id':'{nothing}'}}]}}}}}}}}]",
            "update[0].tags.core.promoted_offer");
    }

    [Fact]
    public async Task An_ended_status_counts_as_not_set()
    {
        var product = (await Add(NewProduct("Pizza"))).Id!.Value;
        Ok(await Catalog.SetStatus(CatalogItemType.Product, product, CatalogStatus.OutOfStock, DateTimeOffset.UtcNow.AddHours(1)));
        const string hide = "'status':{'OutOfStock':{'previous':null,'new':'permanent'}}";
        await Refused($"'update':[{{'type':'product','id':'{product}',{hide}}}]", "update[0].status.OutOfStock");

        await EndStatuses();
        await Apply($"'update':[{{'type':'product','id':'{product}',{hide}}}]");
        Assert.Equal(ICatalogEntry.Permanent, (await Row<Product>(product)).OutOfStockUntilUtc);
    }

    [Fact]
    public async Task A_status_date_matches_in_any_time_zone_and_without_its_fraction()
    {
        var product = (await Add(NewProduct("Pizza"))).Id!.Value;
        Ok(await Catalog.SetStatus(CatalogItemType.Product, product, CatalogStatus.Hidden, new DateTimeOffset(2099, 1, 4, 5, 0, 0, 123, TimeSpan.Zero)));
        await Apply($"'update':[{{'type':'product','id':'{product}','status':{{'Hidden':{{'previous':'2099-01-04T00:00:00-05:00','new':null}}}}}}]");
        Assert.Null((await Row<Product>(product)).HiddenUntilUtc);
    }

    // ---- SKUs ----

    [Fact]
    public async Task Skus_can_be_traded_but_not_taken()
    {
        var product = await Add(NewProduct("Pizza", NewVariant("Large", 10m, "A"), NewVariant("Small", 6m, "B")));
        var other = (await Add(NewProduct("Pie", NewVariant("Slice", 3m, "C")))).Variants!.Single().Id!.Value;
        var ids = product.Variants!.ToDictionary(v => v.Name!, v => v.Id!.Value);
        string Sku(Guid id, string from, string to) => $"{{'type':'variant','id':'{id}','values':{{'Sku':{{'previous':'{from}','new':'{to}'}}}}}}";

        await Refused($"'update':[{Sku(ids["Large"], "A", "C")}]", "update[0].values.Sku");
        var result = await Apply($"'update':[{Sku(ids["Large"], "A", "B")},{Sku(ids["Small"], "B", "A")}]");
        Assert.Equal(("B", "A"), ((await Row<Variant>(ids["Large"])).Sku, (await Row<Variant>(ids["Small"])).Sku));

        // Someone gives A to another variant, so only half of the trade could go back, and B is still in use.
        Ok(await Catalog.UpdateProduct((await Read(ids["Small"])) with { Variants = [.. (await Read(ids["Small"])).Variants!.Select(v => v.Id == ids["Small"] ? v with { Sku = "Z" } : v)] }));
        Assert.Equal(["update[1].values.Sku"], (await Undo(result)).Select(p => p.Path));
        Assert.Equal(("A", "Z", "C"), ((await Row<Variant>(ids["Large"])).Sku, (await Row<Variant>(ids["Small"])).Sku, (await Row<Variant>(other)).Sku));

        async Task<CatalogProductDto> Read(Guid variant) => Ok(await Catalog.FindProduct((await Row<Variant>(variant)).ProductId, Everything)).Results.Single() with { Options = null };
    }

    // ---- Categories ----

    [Fact]
    public async Task A_category_can_only_go_once_the_batch_leaves_it_empty()
    {
        var parent = await AddCategory("Parent");
        var child = await AddCategory("Child", parent);
        var target = await AddCategory("Target");
        var product = (await Add(NewProduct("Pizza") with { CatalogProductGroup = ById(child) })).Id!.Value;
        var move = $"'update':[{{'type':'product','id':'{product}','values':{{'GroupId':{{'previous':'{child}','new':'{target}'}}}}}}]";

        await Refused($"'remove':[{Remove("category", child)}]", "remove[0]");
        await Refused($"{move},'remove':[{Remove("category", parent)}]", "remove[0]");
        await Refused($"{move},'remove':[{Remove("category", target)}]", "remove[0]");
        var before = await Dump();
        var result = await Apply($"{move},'remove':[{Remove("category", parent)},{Remove("category", child)}]");
        Assert.Empty(await Undo(result));
        Assert.Equal(before, await Dump());
    }

    [Fact]
    public async Task Categories_can_trade_places_but_not_form_a_loop()
    {
        var a = await AddCategory("A");
        var b = await AddCategory("B", a);
        string Move(Guid id, string from, string to) => $"{{'type':'category','id':'{id}','values':{{'ParentId':{{'previous':{from},'new':{to}}}}}}}";
        await Refused($"'update':[{Move(a, "null", $"'{b}'")}]", "update[0]");

        var before = await Dump();
        var result = await Apply($"'update':[{Move(a, "null", $"'{b}'")},{Move(b, $"'{a}'", "null")}]");
        Assert.Equal(b, (await Row<ProductGroup>(a)).ParentId);
        Assert.Empty(await Undo(result));
        Assert.Equal(before, await Dump());
    }

    // ---- Trash and snapshots ----

    [Fact]
    public async Task Restoring_hides_unless_the_batch_says_otherwise()
    {
        var hidden = (await Add(NewProduct("Hidden"))).Id!.Value;
        var shown = (await Add(NewProduct("Shown"))).Id!.Value;
        Ok(await Catalog.ArchiveProduct(hidden));
        Ok(await Catalog.ArchiveProduct(shown));
        var before = await Dump();

        var result = await Apply($"'update':[{Restore("product", hidden)},{Restore("product", shown, ",'status':{'Hidden':{'previous':null,'new':null}}")}]");
        Assert.Equal((ICatalogEntry.Permanent, null), ((await Row<Product>(hidden)).HiddenUntilUtc, (await Row<Product>(shown)).HiddenUntilUtc));
        Assert.Empty(await Undo(result));
        Assert.Equal(before, await Dump());
    }

    [Fact]
    public async Task Only_changes_to_a_products_content_write_a_snapshot()
    {
        var option = await AddOption("Bacon");
        var product = await Add(NewProduct("Pizza", NewVariant("Large", 10m), NewVariant("Small", 6m)) with { Options = [new(null, option, null, null)] });
        Guid id = product.Id!.Value;
        var variants = product.Variants!.ToDictionary(v => v.Name!, v => v.Id!.Value);

        await Apply($"'update':[{{'type':'product','id':'{id}','status':{{'OutOfStock':{{'previous':null,'new':'permanent'}}}},'tags':{{'core.highlighted':{{'previous':null,'new':{{}}}}}}}}]");
        Assert.Equal(1, await Snapshots(id));
        await Apply($"'update':[{Price(variants["Large"], 10, 8)},{Price(variants["Small"], 6, 5)}]");
        Assert.Equal(2, await Snapshots(id));
        await Apply($"'update':[{{'type':'option','id':'{option}','values':{{'PriceDelta':{{'previous':1,'new':2}}}}}}]");
        Assert.Equal(3, await Snapshots(id));
    }

    // ---- Undo ----

    [Fact]
    public async Task Undo_leaves_later_changes_alone_and_puts_back_the_rest()
    {
        var product = await Add(NewProduct("Pizza", NewVariant("Large", 10m), NewVariant("Small", 6m)));
        var ids = product.Variants!.ToDictionary(v => v.Name!, v => v.Id!.Value);
        var sale = await Apply($"'update':[{Price(ids["Large"], 10, 8)},{Price(ids["Small"], 6, 5)}]");
        await Apply($"'update':[{Price(ids["Large"], 8, 12)}]");

        Assert.Equal(["update[0].values.Price"], (await Undo(sale)).Select(p => p.Path));
        Assert.Equal((12m, 6m), ((await Row<Variant>(ids["Large"])).Price, (await Row<Variant>(ids["Small"])).Price));
    }

    [Fact]
    public async Task Undo_ends_a_sale_on_something_that_went_in_the_trash()
    {
        var product = await Add(NewProduct("Pizza", NewVariant("Large", 10m)));
        var variant = product.Variants!.Single().Id!.Value;
        var sale = await Apply($"'update':[{Price(variant, 10, 8)}]");
        Ok(await Catalog.ArchiveProduct(product.Id!.Value));

        Assert.Empty(await Undo(sale));
        Assert.Equal(10m, (await Row<Variant>(variant)).Price);
    }

    [Fact]
    public async Task Undo_keeps_a_new_category_someone_has_used_since()
    {
        var result = await Apply(@"'add':[{'type':'category','key':'a','values':{'Name':{'new':'A'}}},
            {'type':'category','key':'b','relations':{'ParentKey':'a'},'values':{'Name':{'new':'B'}}},{'type':'category','key':'c','values':{'Name':{'new':'C'}}}]");
        await Add(NewProduct("Pizza") with { CatalogProductGroup = ById(result.AddedIds["b"]) });

        Assert.Equal(["remove[0]", "remove[1]"], (await Undo(result)).Select(p => p.Path).Order());
        Assert.Null((await Row<ProductGroup>(result.AddedIds["a"])).ArchivedUtc);
        Assert.Null((await Row<ProductGroup>(result.AddedIds["b"])).ArchivedUtc);
        Assert.NotNull((await Row<ProductGroup>(result.AddedIds["c"])).ArchivedUtc);
    }

    [Fact]
    public async Task Undo_leaves_a_product_where_it_is_when_its_old_category_is_gone()
    {
        var from = await AddCategory("From");
        var to = await AddCategory("To");
        var product = (await Add(NewProduct("Pizza") with { CatalogProductGroup = ById(from) })).Id!.Value;
        var result = await Apply($"'update':[{{'type':'product','id':'{product}','values':{{'GroupId':{{'previous':'{from}','new':'{to}'}},'Description':{{'previous':null,'new':'x'}}}}}}]");
        Ok(await Catalog.ArchiveProductGroup(from));

        Assert.Equal(["update[0]"], (await Undo(result)).Select(p => p.Path));
        var row = await Row<Product>(product);
        Assert.Equal((to, null), (row.GroupId!.Value, row.Description));
    }

    [Fact]
    public async Task A_removed_item_comes_back_with_the_statuses_it_had()
    {
        var product = (await Add(NewProduct("Pizza"))).Id!.Value;
        Ok(await Catalog.SetStatus(CatalogItemType.Product, product, CatalogStatus.OutOfStock, ICatalogEntry.Permanent));
        var before = await Dump();
        var result = await Apply($"'remove':[{Remove("product", product)}]");
        Assert.Empty(await Undo(result));
        Assert.Equal(before, await Dump());
    }
}
