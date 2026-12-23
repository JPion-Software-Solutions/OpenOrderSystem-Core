using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Catalog;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>
/// Archiving and restoring products through <see cref="CatalogService"/>, against a migrated SQLite database.
/// </summary>
public sealed class ProductArchiveTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private ContextFactory _factory = null!;
    private CatalogService _catalog = null!;
    private readonly Product _product = new() { Name = "Pumpkin Pie", Variants = [new Variant { Name = "Slice", Price = 3.99m }] };

    public async Task InitializeAsync()
    {
        _connection.Open();
        _factory = new ContextFactory(new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options);
        _catalog = new CatalogService(_factory);
        await using var db = _factory.CreateDbContext();
        await db.Database.MigrateAsync();
        db.Products.Add(_product);
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync()
    {
        _connection.Dispose();
        return Task.CompletedTask;
    }

    private async Task<DateTimeOffset?> StoredDate()
    {
        await using var db = _factory.CreateDbContext();
        return await db.Products.Where(p => p.Id == _product.Id).Select(p => p.ArchivedUtc).SingleAsync();
    }

    [Fact]
    public async Task Archiving_records_when_and_hides_the_product_and_its_variants_from_reads()
    {
        var start = DateTimeOffset.UtcNow.AddSeconds(-1);

        var result = await _catalog.ArchiveProduct(_product.Id);

        Assert.True(result.IsSuccess, result.Message);
        Assert.True(result.Results.Single().IsArchived);
        Assert.InRange((await StoredDate())!.Value, start, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal(CatalogResultStatus.NotFound, (await _catalog.FindProduct(_product.Id)).Status);
        Assert.Equal(CatalogResultStatus.NotFound, (await _catalog.FindVariant(_product.Variants[0].Id)).Status);
        Assert.True((await _catalog.FindProduct(_product.Id, ProductLocatorFlags.IncludeArchived)).IsSuccess);
    }

    [Fact]
    public async Task Archiving_again_keeps_the_original_date()
    {
        await _catalog.ArchiveProduct(_product.Id);
        var first = await StoredDate();

        await _catalog.ArchiveProduct(_product.Id);

        Assert.Equal(first, await StoredDate());
    }

    [Fact]
    public async Task Restoring_clears_the_date()
    {
        await _catalog.ArchiveProduct(_product.Id);

        var result = await _catalog.RestoreProduct(_product.Id);

        Assert.False(result.Results.Single().IsArchived);
        Assert.Null(await StoredDate());
        Assert.True((await _catalog.FindProduct(_product.Id)).IsSuccess);
        Assert.True((await _catalog.FindVariant(_product.Variants[0].Id)).IsSuccess);
    }

    private sealed class ContextFactory(DbContextOptions<SqliteOosDbContext> options) : IDbContextFactory<OosDbContext>
    {
        public OosDbContext CreateDbContext() => new SqliteOosDbContext(options);
    }
}
