using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>
/// Adding and updating catalog items: returned IDs, groups, clearing fields and metadata.
/// </summary>
public sealed class CatalogUpdateTests : CatalogTestBase
{
    private static Dictionary<string, JsonElement> Json(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private async Task<CatalogProductDto> Read(Guid id) => Ok(await Catalog.FindProduct(id, Everything)).Results.Single();

    [Fact]
    public async Task Adding_media_returns_the_new_item()
    {
        var media = Ok(await Catalog.AddMedia(new(null, null, "Pie", null, "pie.png", null, null, null, null, null, null, null))).Results.Single();

        Assert.Equal("Pie", Ok(await Catalog.FindMedia(media.Id!.Value)).Results.Single().Name);
    }

    [Fact]
    public async Task A_product_reads_back_its_group_and_can_leave_it()
    {
        var pizzas = await AddCategory("Pizzas");
        var added = await Add(NewProduct("Cheese") with { CatalogProductGroup = ById(pizzas) });
        Assert.Equal("Pizzas", added.CatalogProductGroup!.Name);
        Assert.Equal("Pizzas", (await Read(added.Id!.Value)).CatalogProductGroup!.Name);

        var updated = Ok(await Catalog.UpdateProduct(added with { CatalogProductGroup = null }, CatalogClearFields.Group)).Results.Single();

        Assert.Null(updated.CatalogProductGroup);
        Assert.Null((await Read(added.Id.Value)).CatalogProductGroup);
    }

    [Fact]
    public async Task Clearing_product_fields_empties_only_those()
    {
        var id = (await Add(NewProduct("Cheese") with { Description = "Plain", Keywords = "pizza" })).Id;

        Ok(await Catalog.UpdateProduct(new(id, null, null, null, null, null, null, null, null, null), CatalogClearFields.Description));

        var read = await Read(id!.Value);
        Assert.Null(read.Description);
        Assert.Equal("pizza", read.Keywords);
        Assert.Equal("Cheese", read.Name);
    }

    [Fact]
    public async Task Clearing_a_field_that_is_also_set_or_does_not_apply_is_refused()
    {
        var product = await Add(NewProduct("Cheese"));

        var both = await Catalog.UpdateProduct(product with { Description = "x" }, CatalogClearFields.Description);
        var wrong = await Catalog.UpdateProduct(product, CatalogClearFields.Parent);

        Assert.Equal(CatalogResultStatus.ValidationError, both.Status);
        Assert.Equal(CatalogResultStatus.ValidationError, wrong.Status);
    }

    [Fact]
    public async Task A_json_null_removes_a_metadata_key()
    {
        var id = (await Add(NewProduct("Cheese") with { Metadata = Json("""{"a":1,"b":2}""") })).Id;

        Ok(await Catalog.UpdateProduct(new(id, null, null, null, Json("""{"a":null,"c":3}"""), null, null, null, null, null)));

        Assert.Equal(["b", "c"], (await Read(id!.Value)).Metadata!.Keys.Order());
    }

    [Fact]
    public async Task Options_store_metadata_and_can_leave_their_group()
    {
        var group = Ok(await Catalog.AddGroup(NewGroup("Cheeses"), CatalogGroupType.Option)).Results.Single().Id;
        var option = Ok(await Catalog.AddOption(new(null, group, "Feta", 1m, null, Json("""{"allergens":["milk"],"x":1}""")))).Results.Single();

        Ok(await Catalog.UpdateOption(new(option.Id, null, null, null, null, Json("""{"x":null}""")), CatalogClearFields.Group));

        var read = Ok(await Catalog.FindOption(option.Id!.Value)).Results.Single();
        Assert.Null(read.GroupId);
        Assert.Equal("milk", Assert.Single(read.Metadata!).Value[0].GetString());
    }

    [Fact]
    public async Task Variant_groups_can_be_managed()
    {
        var id = Ok(await Catalog.AddGroup(NewGroup("Large"), CatalogGroupType.Variant)).Results.Single().Id!.Value;
        Ok(await Catalog.UpdateGroup(new(id, null, "XL", null, null), CatalogGroupType.Variant));
        Assert.Equal("XL", Ok(await Catalog.FindGroup(id, CatalogGroupType.Variant)).Results.Single().Name);

        Ok(await Catalog.DeleteGroup(id, CatalogGroupType.Variant));

        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.FindGroup(id, CatalogGroupType.Variant)).Status);
    }

    [Fact]
    public async Task A_group_can_move_to_the_top_level_but_not_inside_itself()
    {
        var top = await AddCategory("Food");
        var child = await AddCategory("Pizzas", top);

        Assert.Equal(CatalogResultStatus.ValidationError,
            (await Catalog.UpdateGroup(ById(top) with { ParentId = child }, CatalogGroupType.Product)).Status);
        Assert.Equal(CatalogResultStatus.ValidationError,
            (await Catalog.UpdateGroup(ById(top) with { ParentId = top }, CatalogGroupType.Product)).Status);
        Ok(await Catalog.UpdateGroup(ById(child), CatalogGroupType.Product, CatalogClearFields.Parent));

        Assert.Null(Ok(await Catalog.FindGroup(child, CatalogGroupType.Product)).Results.Single().ParentId);
    }

    [Fact]
    public async Task Groups_are_listed_in_menu_order()
    {
        await AddCategory("Drinks", sort: 2);
        await AddCategory("Sides", sort: 1);
        await AddCategory("Pizzas", sort: 1);

        Assert.Equal(["Pizzas", "Sides", "Drinks"], Ok(await Catalog.ListGroups(CatalogGroupType.Product)).Results.Select(g => g.Name));
    }

    [Fact]
    public async Task Links_to_things_that_do_not_exist_are_refused_and_save_nothing()
    {
        var product = await Add(NewProduct("Cheese"));

        var result = await Catalog.UpdateProduct(product with { Name = "Changed", CatalogProductGroup = ById(Guid.NewGuid()) });

        Assert.Equal(CatalogResultStatus.ValidationError, result.Status);
        Assert.Equal("Cheese", (await Read(product.Id!.Value)).Name);
    }

    [Fact]
    public async Task The_snapshot_has_the_cover_media_set_in_the_same_update()
    {
        var media = Ok(await Catalog.AddMedia(new(null, null, "Pie", null, "pie.png", null, null, null, null, null, null, null))).Results.Single();
        var product = await Add(NewProduct("Pie"));

        Ok(await Catalog.UpdateProduct(product with { CoverMedia = media }));

        var snapshot = Ok(await Catalog.FindProduct(product.Id!.Value, ProductLocatorFlags.IncludeSnapshot)).Results.Single().CurrentSnapshot!;
        Assert.Contains("pie.png", snapshot.SnapshotJson);
    }

    [Fact]
    public async Task New_variants_are_returned_and_snapshotted_once()
    {
        var product = await Add(NewProduct("Cheese", NewVariant("Large", 12m)));
        Assert.Single(product.Variants!);

        var updated = Ok(await Catalog.UpdateProduct(product with { Variants = [.. product.Variants!, NewVariant("Small", 8m)] })).Results.Single();
        Assert.Equal(2, updated.Variants!.Count);

        await using var db = Db();
        var snapshots = await db.ProductSnapshots.OrderBy(s => s.CreatedUtc).Select(s => s.SnapshotJson).ToListAsync();
        Assert.Equal([1, 2], snapshots.Select(s => JsonDocument.Parse(s).RootElement.GetProperty("Variants").GetArrayLength()));
    }

    [Fact]
    public async Task Flags_groups_and_new_fields_do_not_change_the_snapshot()
    {
        // 10.5, not 10: SQLite reads a whole price back as 10.0, which alone changes the snapshot once.
        var product = await Add(NewProduct("Cheese", NewVariant("Large", 10.5m)));
        var category = await AddCategory("Pizzas");

        Ok(await Catalog.UpdateProduct(product with { CatalogProductGroup = ById(category) }));
        Ok(await Catalog.SetStatus(CatalogItemType.Variant, product.Variants!.Single().Id!.Value, CatalogStatus.Hidden, ICatalogEntry.Permanent));
        Ok(await Catalog.UpdateProduct(new(product.Id, "Cheese", null, null, null, null, null, null, null, null)));

        await using var db = Db();
        var json = Assert.Single(await db.ProductSnapshots.Where(s => s.ProductId == product.Id).Select(s => s.SnapshotJson).ToListAsync());
        // Shapes older snapshots don't have would give every product a new hash.
        Assert.DoesNotContain("ArchivedUtc", json);
        Assert.DoesNotContain("HiddenByGroup", json);
        Assert.DoesNotContain("\"Status\"", json);
        Assert.DoesNotContain("\"Tags\"", json);
    }
}
