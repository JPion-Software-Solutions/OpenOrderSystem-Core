using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>Statuses that end on their own, and internal-only items.</summary>
public sealed class CatalogStatusTests : CatalogTestBase
{
    private const ProductLocatorFlags Children = ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeOptions;

    private async Task<CatalogProductDto?> Read(Guid? id, ProductLocatorFlags extra = ProductLocatorFlags.None) =>
        (await Catalog.FindProduct(id!.Value, Children | extra)).Results.SingleOrDefault();

    [Fact]
    public async Task A_status_ends_on_its_own()
    {
        var id = (await Add(NewProduct("Pumpkin Pie"))).Id!.Value;
        var until = DateTimeOffset.UtcNow.AddDays(3);
        Ok(await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.Hidden, until));

        Assert.Null(await Read(id));
        var hidden = (await Read(id, ProductLocatorFlags.IncludeHidden))!.Status!.Hidden!;
        Assert.False(hidden.IsPermanent);
        Assert.Equal(until, hidden.Until, TimeSpan.FromMilliseconds(1));

        await EndStatuses();
        Assert.Null((await Read(id))!.Status!.Hidden);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_permanent_status_reads_back_as_permanent(bool maxValue)
    {
        var id = (await Add(NewProduct("Pie"))).Id!.Value;
        Ok(await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.OutOfStock,
            maxValue ? DateTimeOffset.MaxValue : ICatalogEntry.Permanent));

        var status = (await Read(id))!.Status!.OutOfStock!;
        Assert.True(status.IsPermanent);
        if (!maxValue) Assert.Equal(ICatalogEntry.Permanent, status.Until);
    }

    [Fact]
    public async Task Dates_are_saved_as_utc_whatever_time_zone_they_were_given_in()
    {
        var until = DateTimeOffset.UtcNow.AddHours(1).ToOffset(TimeSpan.FromHours(-5));
        var added = (await Add(NewProduct("Pie") with { Status = new(new(until), new(until), new(until)) })).Id!.Value;
        var changed = (await Add(NewProduct("Cake"))).Id!.Value;
        foreach (var status in Enum.GetValues<CatalogStatus>())
            Ok(await Catalog.SetStatus(CatalogItemType.Product, changed, status, until));

        await using var db = Db();
        foreach (var product in await db.Products.ToListAsync())
        foreach (var date in new[] { product.HiddenUntilUtc, product.InternalUntilUtc, product.OutOfStockUntilUtc })
        {
            Assert.Equal(TimeSpan.Zero, date!.Value.Offset);
            Assert.Equal(until, date.Value, TimeSpan.FromMilliseconds(1));
        }
        Assert.Null(await Read(added));
        Assert.Null(await Read(changed));
    }

    [Fact]
    public void An_entry_has_a_status_until_its_date_passes()
    {
        var future = DateTimeOffset.UtcNow.AddMinutes(1);
        var past = DateTimeOffset.UtcNow.AddMinutes(-1);
        ICatalogItem none = new Product();
        ICatalogItem active = new Product { HiddenUntilUtc = future, InternalUntilUtc = future, OutOfStockUntilUtc = future, ArchivedUtc = past };
        ICatalogItem ended = new Product { HiddenUntilUtc = past, InternalUntilUtc = past, OutOfStockUntilUtc = past };

        Assert.Equal((false, false, false, false), Statuses(none));
        Assert.Equal((true, true, true, true), Statuses(active));
        Assert.Equal((false, false, false, false), Statuses(ended));

        static (bool, bool, bool, bool) Statuses(ICatalogItem i) => (i.IsHidden, i.IsInternal, i.IsOutOfStock, i.IsArchived);
    }

    [Fact]
    public async Task Statuses_are_independent_and_can_be_cleared()
    {
        var id = (await Add(NewProduct("Pie"))).Id!.Value;
        Ok(await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.InternalOnly, ICatalogEntry.Permanent));
        Ok(await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.Hidden, ICatalogEntry.Permanent));

        // Staff ordering asks for internal items but not hidden ones.
        Assert.Null(await Read(id, ProductLocatorFlags.IncludeInternal));
        Ok(await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.Hidden, null));

        Assert.Null(await Read(id));
        Assert.Null(await Read(id, ProductLocatorFlags.IncludeHidden));
        Assert.NotNull((await Read(id, ProductLocatorFlags.IncludeInternal))!.Status!.InternalOnly);
    }

    [Fact]
    public async Task Internal_variants_options_and_categories_need_IncludeInternal()
    {
        var until = ICatalogEntry.Permanent;
        var category = await AddCategory("Pizzas");
        var option = await AddOption("Bacon");
        var product = await Add(NewProduct("Cheese", NewVariant("Large", 12m)) with
            { CatalogProductGroup = ById(category), Options = [new(null, option, null, null)] });
        var variant = product.Variants!.Single().Id!.Value;
        Ok(await Catalog.SetStatus(CatalogItemType.Variant, variant, CatalogStatus.InternalOnly, until));
        Ok(await Catalog.SetStatus(CatalogItemType.Option, option, CatalogStatus.InternalOnly, until));

        var customer = (await Read(product.Id))!;
        var staff = (await Read(product.Id, ProductLocatorFlags.IncludeInternal))!;
        Assert.Empty(customer.Variants!);
        Assert.Empty(customer.Options!);
        Assert.Single(staff.Variants!);
        Assert.Single(staff.Options!);
        Assert.False((await Catalog.FindVariant(variant, CatalogVisibility.IncludeHidden)).IsSuccess);
        Assert.True((await Catalog.FindVariant(variant, CatalogVisibility.IncludeInternal)).IsSuccess);
        Assert.False((await Catalog.FindOption(option)).IsSuccess);
        Assert.True((await Catalog.FindOption(option, CatalogVisibility.IncludeInternal)).IsSuccess);

        Ok(await Catalog.SetProductGroupStatus(category, CatalogStatus.InternalOnly, until));
        Assert.Null(await Read(product.Id));
        Assert.True((await Read(product.Id, ProductLocatorFlags.IncludeInternal))!.InternalByGroup);
        Assert.Empty((await Catalog.ListGroups(CatalogGroupType.Product)).Results);
        Assert.Single((await Catalog.ListGroups(CatalogGroupType.Product, CatalogVisibility.IncludeInternal)).Results);
    }

    [Fact]
    public async Task Bad_status_changes_are_refused()
    {
        var category = await AddCategory("Pizzas");
        var id = (await Add(NewProduct("Pie"))).Id!.Value;
        var past = DateTimeOffset.UtcNow.AddMinutes(-1);

        Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.Hidden, past)).Status);
        Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.SetStatus(CatalogItemType.Any, id, CatalogStatus.Hidden, null)).Status);
        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.SetStatus(CatalogItemType.Option, id, CatalogStatus.Hidden, null)).Status);
        Assert.Equal(CatalogResultStatus.ValidationError,
            (await Catalog.SetProductGroupStatus(category, CatalogStatus.OutOfStock, ICatalogEntry.Permanent)).Status);
        Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.AddProduct(NewProduct("Old") with { Status = new(Hidden: new(past)) })).Status);
    }

    [Fact]
    public async Task Updating_a_product_leaves_statuses_alone()
    {
        var product = await Add(NewProduct("Pie", NewVariant("Slice", 3m)));
        var variant = product.Variants!.Single();
        Ok(await Catalog.SetStatus(CatalogItemType.Product, product.Id!.Value, CatalogStatus.OutOfStock, ICatalogEntry.Permanent));
        Ok(await Catalog.SetStatus(CatalogItemType.Variant, variant.Id!.Value, CatalogStatus.OutOfStock, ICatalogEntry.Permanent));

        // The payload was read before the statuses changed.
        var updated = Ok(await Catalog.UpdateProduct(product with { Name = "Apple Pie" })).Results.Single();

        Assert.NotNull(updated.Status!.OutOfStock);
        Assert.NotNull(updated.Variants!.Single().Status!.OutOfStock);
    }
}
