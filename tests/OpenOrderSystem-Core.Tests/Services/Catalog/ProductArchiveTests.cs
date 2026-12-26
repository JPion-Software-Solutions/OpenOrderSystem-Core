using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Services.Catalog;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>
/// Archiving and restoring products through <see cref="CatalogService"/>, against a migrated SQLite database.
/// </summary>
public sealed class ProductArchiveTests : CatalogTestBase
{
    private readonly Product _product = new() { Name = "Pumpkin Pie", Variants = [new Variant { Name = "Slice", Price = 3.99m }] };

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        await using var db = Db();
        db.Products.Add(_product);
        await db.SaveChangesAsync();
    }

    private async Task<DateTimeOffset?> StoredDate()
    {
        await using var db = Db();
        return await db.Products.Where(p => p.Id == _product.Id).Select(p => p.ArchivedUtc).SingleAsync();
    }

    [Fact]
    public async Task Archiving_records_when_and_hides_the_product_and_its_variants_from_reads()
    {
        var start = DateTimeOffset.UtcNow.AddSeconds(-1);

        var result = await Catalog.ArchiveProduct(_product.Id);

        Assert.True(result.IsSuccess, result.Message);
        Assert.True(result.Results.Single().IsArchived);
        Assert.InRange((await StoredDate())!.Value, start, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.FindProduct(_product.Id)).Status);
        Assert.Equal(CatalogResultStatus.NotFound, (await Catalog.FindVariant(_product.Variants[0].Id)).Status);
        Assert.True((await Catalog.FindProduct(_product.Id, ProductLocatorFlags.IncludeArchived)).IsSuccess);
    }

    [Fact]
    public async Task Archiving_again_keeps_the_original_date()
    {
        await Catalog.ArchiveProduct(_product.Id);
        var first = await StoredDate();

        await Catalog.ArchiveProduct(_product.Id);

        Assert.Equal(first, await StoredDate());
    }

    [Fact]
    public async Task Restoring_clears_the_date_and_brings_it_back_hidden()
    {
        await Catalog.ArchiveProduct(_product.Id);

        var result = await Catalog.RestoreProduct(_product.Id);

        Assert.False(result.Results.Single().IsArchived);
        Assert.Null(await StoredDate());
        Assert.True(result.Results.Single().Status!.Hidden!.IsPermanent);
        Assert.False((await Catalog.FindProduct(_product.Id)).IsSuccess);
        Assert.True((await Catalog.FindProduct(_product.Id, ProductLocatorFlags.IncludeHidden)).IsSuccess);
        Assert.True((await Catalog.FindVariant(_product.Variants[0].Id, CatalogVisibility.IncludeHidden)).IsSuccess);
    }
}
