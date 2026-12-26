using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>
/// Archiving and hiding variants, options and categories, and what reads return because of it.
/// </summary>
public sealed class CatalogVisibilityTests : CatalogTestBase
{
    private static CatalogProductOptionDto Link(Guid optionId) => new(null, optionId, null, null);

    private async Task<CatalogProductDto?> Read(Guid? id, ProductLocatorFlags extra = ProductLocatorFlags.None) =>
        (await Catalog.FindProduct(id!.Value, ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeOptions | extra)).Results.SingleOrDefault();

    private static IEnumerable<string?> VariantNames(CatalogProductDto? p) => p!.Variants!.Select(v => v.Name).Order();

    [Fact]
    public async Task Leaving_a_variant_out_of_an_update_archives_it()
    {
        var product = await Add(NewProduct("Cheese", NewVariant("Large", 12m, "LG"), NewVariant("Small", 8m)));
        var large = product.Variants!.Single(v => v.Name == "Large");

        Ok(await Catalog.UpdateProduct(product with { Variants = [product.Variants!.Single(v => v.Name == "Small")] }));

        Assert.Equal(["Small"], VariantNames(await Read(product.Id)));
        Assert.Equal(["Large", "Small"], VariantNames(await Read(product.Id, ProductLocatorFlags.IncludeArchived)));
        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.FindVariant(large.Id!.Value)).Status);
        Assert.NotNull(Ok(await Catalog.FindVariant(large.Id.Value, CatalogVisibility.IncludeArchived)).Results.Single().ArchivedUtc);

        Ok(await Catalog.RestoreVariant(large.Id.Value));
        Assert.Equal(["Small"], VariantNames(await Read(product.Id)));
        Ok(await Catalog.SetStatus(CatalogItemType.Variant, large.Id.Value, CatalogStatus.Hidden, null));
        Assert.Equal(["Large", "Small"], VariantNames(await Read(product.Id)));
    }

    [Fact]
    public async Task Editing_an_archived_variant_does_not_restore_it()
    {
        var product = await Add(NewProduct("Cheese", NewVariant("Large", 12m)));
        Ok(await Catalog.ArchiveVariant(product.Variants!.Single().Id!.Value));
        var loaded = (await Read(product.Id, ProductLocatorFlags.IncludeArchived))!;

        Ok(await Catalog.UpdateProduct(loaded with { Variants = [loaded.Variants!.Single() with { Price = 13m }] }));

        Assert.Empty((await Read(product.Id))!.Variants!);
        Assert.Equal(13m, (await Read(product.Id, ProductLocatorFlags.IncludeArchived))!.Variants!.Single().Price);
    }

    [Fact]
    public async Task Archiving_and_restoring_a_variant_snapshots_the_product()
    {
        var product = await Add(NewProduct("Cheese", NewVariant("Large", 12m), NewVariant("Small", 8m)));
        var large = product.Variants!.Single(v => v.Name == "Large").Id!.Value;

        Ok(await Catalog.ArchiveVariant(large));

        await using var db = Db();
        var snapshots = await db.ProductSnapshots.OrderBy(s => s.CreatedUtc).Select(s => s.SnapshotJson).ToListAsync();
        Assert.Equal(2, snapshots.Count);
        Assert.Contains("Large", snapshots[0]);
        Assert.DoesNotContain("Large", snapshots[1]);
    }

    [Fact]
    public async Task An_archived_variants_sku_cannot_be_reused()
    {
        var product = await Add(NewProduct("Cheese", NewVariant("Large", 12m, "LG")));

        // Archived by the same update that tries to reuse it.
        var same = await Catalog.UpdateProduct(product with { Variants = [NewVariant("XL", 14m, "LG")] });
        Ok(await Catalog.ArchiveVariant(product.Variants!.Single().Id!.Value));
        var other = await Catalog.AddProduct(NewProduct("Veggie", NewVariant("Large", 12m, "LG")));

        Assert.Equal(CatalogResultStatus.Conflict, same.Status);
        Assert.Equal(CatalogResultStatus.Conflict, other.Status);
        Assert.Contains("archived", other.Message);
    }

    [Fact]
    public async Task An_archived_option_leaves_products_and_comes_back_when_restored()
    {
        var option = await AddOption("Bacon");
        var product = await Add(NewProduct("Cheese") with { Options = [Link(option)] });

        Ok(await Catalog.ArchiveOption(option));

        var loaded = (await Read(product.Id))!;
        Assert.Empty(loaded.Options!);
        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.FindOption(option)).Status);
        Assert.Equal(CatalogResultStatus.ValidationError,
            (await Catalog.AddProduct(NewProduct("Veggie") with { Options = [Link(option)] })).Status);

        // Saving the product meanwhile must not drop a link its editor couldn't see.
        Ok(await Catalog.UpdateProduct(loaded));
        Ok(await Catalog.RestoreOption(option));
        Assert.Empty((await Read(product.Id))!.Options!);
        Assert.Equal(option, (await Read(product.Id, ProductLocatorFlags.IncludeHidden))!.Options!.Single().OptionId);
    }

    [Fact]
    public async Task Hidden_items_are_left_out_unless_asked_for()
    {
        var option = await AddOption("Bacon");
        var product = await Add(NewProduct("Cheese", NewVariant("Large", 12m), NewVariant("Small", 8m)) with { Options = [Link(option)] });
        var large = product.Variants!.Single(v => v.Name == "Large").Id!.Value;
        Ok(await Catalog.SetStatus(CatalogItemType.Variant, large, CatalogStatus.Hidden, ICatalogEntry.Permanent));
        Ok(await Catalog.SetStatus(CatalogItemType.Option, option, CatalogStatus.Hidden, ICatalogEntry.Permanent));

        var customer = (await Read(product.Id))!;
        var staff = (await Read(product.Id, ProductLocatorFlags.IncludeHidden))!;

        Assert.Equal(["Small"], VariantNames(customer));
        Assert.Empty(customer.Options!);
        Assert.Equal(["Large", "Small"], VariantNames(staff));
        Assert.Single(staff.Options!);
        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.FindVariant(large)).Status);
        Ok(await Catalog.FindVariant(large, CatalogVisibility.IncludeHidden));
        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.FindOption(option)).Status);
        Ok(await Catalog.FindOption(option, CatalogVisibility.IncludeHidden));

        Ok(await Catalog.SetStatus(CatalogItemType.Product, product.Id!.Value, CatalogStatus.Hidden, ICatalogEntry.Permanent));
        Assert.Null(await Read(product.Id));
        Assert.NotNull(await Read(product.Id, ProductLocatorFlags.IncludeHidden));
    }

    [Fact]
    public async Task A_product_can_be_added_already_hidden()
    {
        var product = await Add(NewProduct("Holiday Pizza") with { Status = new(Hidden: CatalogStatusPeriod.Permanent) });

        Assert.Null(await Read(product.Id));
    }

    [Fact]
    public async Task Hiding_a_category_hides_everything_under_it_and_showing_it_brings_the_same_items_back()
    {
        var food = await AddCategory("Food");
        var pizzas = await AddCategory("Pizzas", food);
        var shown = await Add(NewProduct("Cheese", NewVariant("Large", 12m)) with { CatalogProductGroup = ById(pizzas) });
        var hidden = await Add(NewProduct("Secret") with { CatalogProductGroup = ById(pizzas), Status = new(Hidden: CatalogStatusPeriod.Permanent) });

        Ok(await Catalog.SetProductGroupStatus(food, CatalogStatus.Hidden, ICatalogEntry.Permanent));

        Assert.Null(await Read(shown.Id));
        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.FindVariant(shown.Variants!.Single().Id!.Value)).Status);
        Assert.Empty(Ok(await Catalog.FindProducts(pizzas)).Results);
        Assert.Empty(Ok(await Catalog.ListGroups(CatalogGroupType.Product)).Results);
        Assert.Equal(2, Ok(await Catalog.ListGroups(CatalogGroupType.Product, CatalogVisibility.IncludeHidden)).Results.Count);
        var staff = (await Read(shown.Id, ProductLocatorFlags.IncludeHidden))!;
        Assert.True(staff.HiddenByGroup);
        Assert.Null(staff.Status!.Hidden);

        Ok(await Catalog.SetProductGroupStatus(food, CatalogStatus.Hidden, null));

        Assert.NotNull(await Read(shown.Id));
        Assert.Null(await Read(hidden.Id));
    }

    [Fact]
    public async Task A_category_is_archived_only_once_empty_and_restored_before_what_was_in_it()
    {
        var food = await AddCategory("Food");
        var pizzas = await AddCategory("Pizzas", food);
        var product = await Add(NewProduct("Cheese") with { CatalogProductGroup = ById(pizzas) });

        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.ArchiveProductGroup(pizzas)).Status);
        Ok(await Catalog.ArchiveProduct(product.Id!.Value));
        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.ArchiveProductGroup(food)).Status);
        Ok(await Catalog.ArchiveProductGroup(pizzas));
        Ok(await Catalog.ArchiveProductGroup(food));

        Assert.Equal(CatalogResultStatus.ValidationError,
            (await Catalog.AddProduct(NewProduct("Veggie") with { CatalogProductGroup = ById(pizzas) })).Status);
        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.RestoreProductGroup(pizzas)).Status);
        Assert.Equal(CatalogResultStatus.Conflict, (await Catalog.RestoreProduct(product.Id.Value)).Status);
        Ok(await Catalog.RestoreProductGroup(food));
        Ok(await Catalog.RestoreProductGroup(pizzas));
        Ok(await Catalog.RestoreProduct(product.Id.Value));
        Assert.Null(await Read(product.Id));
        Assert.NotNull(await Read(product.Id, ProductLocatorFlags.IncludeHidden));
    }

    [Fact]
    public async Task Categories_cannot_be_deleted()
    {
        var id = await AddCategory("Pizzas");

        Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.DeleteGroup(id, CatalogGroupType.Product)).Status);
        Ok(await Catalog.FindGroup(id, CatalogGroupType.Product));
    }
}
