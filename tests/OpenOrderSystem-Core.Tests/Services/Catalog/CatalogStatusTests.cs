using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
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
        var until = Clock.GetUtcNow().AddDays(3);
        Ok(await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.Hidden, until));

        Assert.Null(await Read(id));
        var hidden = (await Read(id, ProductLocatorFlags.IncludeHidden))!.Status!.Hidden!;
        Assert.False(hidden.IsPermanent);
        Assert.Equal(until, hidden.Until, TimeSpan.FromMilliseconds(1));

        Clock.Advance(TimeSpan.FromDays(3) + TimeSpan.FromSeconds(1));
        Assert.Null((await Read(id))!.Status!.Hidden);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_permanent_status_reads_back_as_permanent_and_lasts(bool maxValue)
    {
        var id = (await Add(NewProduct("Pie"))).Id!.Value;
        Ok(await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.OutOfStock,
            maxValue ? DateTimeOffset.MaxValue : CatalogStatusTime.Permanent));

        Clock.Advance(TimeSpan.FromDays(3650));

        var status = (await Read(id))!.Status!.OutOfStock!;
        Assert.True(status.IsPermanent);
        Assert.Equal(CatalogStatusTime.Permanent, status.Until);
    }

    [Fact]
    public async Task An_end_given_in_local_time_ends_at_the_right_moment()
    {
        var id = (await Add(NewProduct("Pie"))).Id!.Value;
        var until = Clock.GetUtcNow().AddHours(1).ToOffset(TimeSpan.FromHours(-5));
        Ok(await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.Hidden, until));

        Assert.Null(await Read(id));
        Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.NotNull(await Read(id));
    }

    [Fact]
    public async Task Statuses_are_independent_and_can_be_cleared()
    {
        var id = (await Add(NewProduct("Pie"))).Id!.Value;
        Ok(await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.InternalOnly, CatalogStatusTime.Permanent));
        Ok(await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.Hidden, CatalogStatusTime.Permanent));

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
        var until = CatalogStatusTime.Permanent;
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
        var past = Clock.GetUtcNow().AddMinutes(-1);

        Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.SetStatus(CatalogItemType.Product, id, CatalogStatus.Hidden, past)).Status);
        Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.SetStatus(CatalogItemType.Any, id, CatalogStatus.Hidden, null)).Status);
        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.SetStatus(CatalogItemType.Option, id, CatalogStatus.Hidden, null)).Status);
        Assert.Equal(CatalogResultStatus.ValidationError,
            (await Catalog.SetProductGroupStatus(category, CatalogStatus.OutOfStock, CatalogStatusTime.Permanent)).Status);
        Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.AddProduct(NewProduct("Old") with { Status = new(Hidden: new(past)) })).Status);
    }

    [Fact]
    public async Task Updating_a_product_leaves_statuses_alone()
    {
        var product = await Add(NewProduct("Pie", NewVariant("Slice", 3m)));
        var variant = product.Variants!.Single();
        Ok(await Catalog.SetStatus(CatalogItemType.Product, product.Id!.Value, CatalogStatus.OutOfStock, CatalogStatusTime.Permanent));
        Ok(await Catalog.SetStatus(CatalogItemType.Variant, variant.Id!.Value, CatalogStatus.OutOfStock, CatalogStatusTime.Permanent));

        // The payload was read before the statuses changed.
        var updated = Ok(await Catalog.UpdateProduct(product with { Name = "Apple Pie" })).Results.Single();

        Assert.NotNull(updated.Status!.OutOfStock);
        Assert.NotNull(updated.Variants!.Single().Status!.OutOfStock);
    }
}
