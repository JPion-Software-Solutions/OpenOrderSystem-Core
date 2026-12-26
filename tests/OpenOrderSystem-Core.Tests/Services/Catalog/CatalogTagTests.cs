using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Catalog.Tags;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>Tags on catalog items, their values, and declaring them.</summary>
public sealed class CatalogTagTests : CatalogTestBase
{
    private const string Highlighted = "core.highlighted", Offer = "core.promoted_offer", Badge = "test.badge", Points = "test.points";

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private async Task<CatalogProductDto> Read(Guid id, ProductLocatorFlags flags = ProductLocatorFlags.None) =>
        Ok(await Catalog.FindProduct(id, flags)).Results.Single();

    private async Task<IReadOnlyList<CatalogItemRef>?> OfferItems(Guid id, ProductLocatorFlags flags = ProductLocatorFlags.None) =>
        (await Read(id, flags)).Tags!.SingleOrDefault(t => t.Key == Offer)?.Value is { } value ? CatalogTagValues.ToItems(value) : null;

    [Fact]
    public async Task Every_kind_of_item_can_be_tagged_and_untagged()
    {
        var option = await AddOption("Bacon");
        var product = await Add(NewProduct("Cheese", NewVariant("Large", 12m)) with { Options = [new(null, option, null, null)] });
        (CatalogItemType Type, Guid Id)[] items =
            [(CatalogItemType.Product, product.Id!.Value), (CatalogItemType.Variant, product.Variants!.Single().Id!.Value), (CatalogItemType.Option, option)];

        foreach (var (type, id) in items) Ok(await Catalog.SetTag(type, id, new(Highlighted)));
        Assert.Equal([Highlighted, Highlighted, Highlighted], await Keys());

        foreach (var (type, id) in items) Ok(await Catalog.RemoveTag(type, id, Highlighted));
        Assert.Empty(await Keys());
        Ok(await Catalog.RemoveTag(CatalogItemType.Product, product.Id.Value, Highlighted));

        async Task<List<string>> Keys()
        {
            var p = await Read(product.Id!.Value, Everything);
            return [.. p.Tags!.Select(t => t.Key), .. p.Variants!.Single().Tags!.Select(t => t.Key), .. p.Options!.Single().Option!.Tags!.Select(t => t.Key)];
        }
    }

    [Fact]
    public async Task Setting_a_tag_again_replaces_its_value()
    {
        var id = (await Add(NewProduct("Pie") with { Tags = [new(Points, Json(2)), new(Badge, Json("New!"))] })).Id!.Value;

        Ok(await Catalog.SetTag(CatalogItemType.Product, id, new(Points, Json(3.5))));
        var tags = (await Read(id)).Tags!.ToDictionary(t => t.Key);
        Assert.Equal(3.5m, tags[Points].Value!.Value.GetDecimal());
        Assert.Equal("New!", tags[Badge].Value!.Value.GetString());

        Ok(await Catalog.SetTag(CatalogItemType.Product, id, new(Points)));
        Assert.Null((await Read(id)).Tags!.Single(t => t.Key == Points).Value);
    }

    [Fact]
    public async Task Tags_that_break_their_declaration_are_refused()
    {
        var product = await Add(NewProduct("Pie", NewVariant("Slice", 3m)));
        var id = product.Id!.Value;
        CatalogTagDto[] bad =
        [
            new("nobody.declared_this"),
            new(Highlighted, Json("a value")),
            new(Badge), new(Badge, Json(5)), new(Badge, Json(" ")),
            new(Points, Json("2")),
            new(Offer), new(Offer, Json("drink")), new(Offer, Json(Array.Empty<object>())),
            new(Offer, Json(new[] { new { type = "product, variant", id } })),
            new(Offer, CatalogTagValues.FromItems([new(CatalogItemType.Product, Guid.NewGuid())])),
            new(Offer, CatalogTagValues.FromItems([new(CatalogItemType.Variant, id)])),
        ];

        foreach (var tag in bad)
        {
            Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.SetTag(CatalogItemType.Product, id, tag)).Status);
            Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.AddProduct(NewProduct("Other") with { Tags = [tag] })).Status);
        }
        // Only goes on products.
        Assert.Equal(CatalogResultStatus.ValidationError,
            (await Catalog.SetTag(CatalogItemType.Variant, product.Variants!.Single().Id!.Value, new(Badge, Json("New!")))).Status);
        Assert.Empty((await Read(id)).Tags!);
    }

    [Fact]
    public async Task Listed_items_are_left_out_for_whoever_cannot_see_them()
    {
        var category = await AddCategory("Drinks");
        var cola = await Add(NewProduct("Cola", NewVariant("Can", 1m)));
        var beer = (await Add(NewProduct("Beer") with { CatalogProductGroup = ById(category) })).Id!.Value;
        var can = cola.Variants!.Single().Id!.Value;
        var bacon = await AddOption("Bacon");
        var burger = (await Add(NewProduct("Burger"))).Id!.Value;
        Ok(await Catalog.SetTag(CatalogItemType.Product, burger, new(Offer, CatalogTagValues.FromItems(
            [new(CatalogItemType.Product, beer), new(CatalogItemType.Variant, can), new(CatalogItemType.Option, bacon), new(CatalogItemType.Option, bacon)]))));
        Assert.Equal([beer, can, bacon], (await OfferItems(burger))!.Select(i => i.Id));

        Ok(await Catalog.SetProductGroupStatus(category, CatalogStatus.InternalOnly, ICatalogEntry.Permanent));
        Assert.Equal([can, bacon], (await OfferItems(burger))!.Select(i => i.Id));
        Assert.Equal([beer, can, bacon], (await OfferItems(burger, ProductLocatorFlags.IncludeInternal))!.Select(i => i.Id));

        // A variant goes with its product, and a tag that needs a list goes with its last item.
        Ok(await Catalog.ArchiveProduct(cola.Id!.Value));
        Ok(await Catalog.ArchiveOption(bacon));
        Assert.Null(await OfferItems(burger));
        Assert.Empty((await Read(burger)).Tags!);
        Assert.Equal(3, (await OfferItems(burger, Everything))!.Count);
    }

    [Fact]
    public async Task A_tag_nobody_declares_any_more_is_kept_but_ignored_and_can_be_removed()
    {
        var id = (await Add(NewProduct("Pie"))).Id!.Value;
        await using (var db = Db())
        {
            db.ProductTags.Add(new ProductTag { ItemId = id, Key = "gone.plugin" });
            await db.SaveChangesAsync();
        }

        Assert.Empty((await Read(id)).Tags!);
        Ok(await Catalog.UpdateProduct((await Read(id)) with { Name = "Apple Pie" }));
        await using (var db = Db()) Assert.Single(await db.ProductTags.ToListAsync());

        Ok(await Catalog.RemoveTag(CatalogItemType.Product, id, "gone.plugin"));
        await using (var db = Db()) Assert.Empty(await db.ProductTags.ToListAsync());
    }

    [Fact]
    public async Task Tags_never_write_a_snapshot()
    {
        var product = await Add(NewProduct("Pie", NewVariant("Slice", 3m)));

        Ok(await Catalog.SetTag(CatalogItemType.Product, product.Id!.Value, new(Highlighted)));
        Ok(await Catalog.UpdateProduct(product));

        await using var db = Db();
        Assert.Single(await db.ProductSnapshots.ToListAsync());
    }

    [Fact]
    public void Core_tags_are_found_at_startup()
    {
        var registry = CatalogTagRegistry.FromLoadedAssemblies();

        Assert.True(registry.TryGet(CoreCatalogTags.Highlighted, out _));
        Assert.True(registry.TryGet(CoreCatalogTags.OnSpecial, out _));
        Assert.True(registry.TryGet(CoreCatalogTags.PromotedOffer, out var offer));
        Assert.Equal(CatalogTagValueType.Items, offer.ValueType);
    }

    [Fact]
    public void Bad_declarations_are_reported_together()
    {
        // The startup scan covers this assembly too, so a really invalid class here would break it. Listing a valid
        // one twice makes a duplicate instead.
        var error = Assert.Throws<InvalidOperationException>(() =>
            CatalogTagRegistry.FromTypes([typeof(PluginTags), typeof(PluginTags)], ["an earlier problem"]));

        Assert.Contains("an earlier problem", error.Message);
        Assert.Contains("\"test.from_plugin\" is declared more than once", error.Message);
        Assert.Equal("test.from_plugin", Assert.Single(CatalogTagRegistry.FromTypes([typeof(PluginTags)], []).Tags).Key);
    }

    private sealed class PluginTags : ICatalogTagSet
    {
        [CatalogTag("From a plugin", "")]
        public const string FromPlugin = "test.from_plugin";
    }
}
