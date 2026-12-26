using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Catalog.Tags;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>
/// A <see cref="CatalogService"/> over an empty, migrated in-memory SQLite database.
/// </summary>
public abstract class CatalogTestBase : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private ContextFactory _factory = null!;

    protected const ProductLocatorFlags Everything = ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeOptions
        | ProductLocatorFlags.IncludeMedia | ProductLocatorFlags.IncludeMetadata | ProductLocatorFlags.IncludeHidden
        | ProductLocatorFlags.IncludeInternal | ProductLocatorFlags.IncludeArchived;

    protected static readonly CatalogTagRegistry TagRegistry = new([
        new("core.highlighted", "Highlighted", "", CatalogItemType.Any, CatalogTagValueType.None, false),
        new("core.promoted_offer", "Promoted offer", "", CatalogItemType.Any, CatalogTagValueType.Items, true),
        new("test.badge", "Badge", "", CatalogItemType.Product, CatalogTagValueType.Text, true),
        new("test.points", "Points", "", CatalogItemType.Any, CatalogTagValueType.Number, false),
    ]);

    protected CatalogService Catalog { get; private set; } = null!;

    public virtual async Task InitializeAsync()
    {
        _connection.Open();
        _factory = new ContextFactory(new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options);
        Catalog = new CatalogService(_factory, TagRegistry);
        await using var db = Db();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        _connection.Dispose();
        return Task.CompletedTask;
    }

    protected IDbContextFactory<OosDbContext> Factory => _factory;

    protected OosDbContext Db() => _factory.CreateDbContext();

    /// <summary>Moves the end of every status to a minute ago, as if that much time had passed.</summary>
    protected async Task EndStatuses()
    {
        DateTimeOffset? past = DateTimeOffset.UtcNow.AddMinutes(-1);
        await using var db = Db();
        await db.Products.Where(x => x.HiddenUntilUtc != null).ExecuteUpdateAsync(s => s.SetProperty(x => x.HiddenUntilUtc, past));
        await db.Products.Where(x => x.InternalUntilUtc != null).ExecuteUpdateAsync(s => s.SetProperty(x => x.InternalUntilUtc, past));
        await db.Products.Where(x => x.OutOfStockUntilUtc != null).ExecuteUpdateAsync(s => s.SetProperty(x => x.OutOfStockUntilUtc, past));
        await db.Variants.Where(x => x.InternalUntilUtc != null).ExecuteUpdateAsync(s => s.SetProperty(x => x.InternalUntilUtc, past));
        await db.Variants.Where(x => x.OutOfStockUntilUtc != null).ExecuteUpdateAsync(s => s.SetProperty(x => x.OutOfStockUntilUtc, past));
        await db.ProductGroups.Where(x => x.InternalUntilUtc != null).ExecuteUpdateAsync(s => s.SetProperty(x => x.InternalUntilUtc, past));
    }

    protected static CatalogProductDto NewProduct(string name, params CatalogVariantDto[] variants) =>
        new(null, name, null, null, null, variants, null, null, null, null);

    protected static CatalogVariantDto NewVariant(string name, decimal price, string? sku = null) =>
        new(null, null, null, name, price, null, null, sku, null, null);

    protected static CatalogGroupDto NewGroup(string name, Guid? parentId = null, int? sort = null) => new(null, parentId, name, null, sort);

    protected static CatalogGroupDto ById(Guid id) => new(id, null, null, null, null);

    protected async Task<CatalogProductDto> Add(CatalogProductDto product) => Ok(await Catalog.AddProduct(product)).Results.Single();

    protected async Task<Guid> AddCategory(string name, Guid? parentId = null, int? sort = null) =>
        Ok(await Catalog.AddGroup(NewGroup(name, parentId, sort), CatalogGroupType.Product)).Results.Single().Id!.Value;

    protected async Task<Guid> AddOption(string name) =>
        Ok(await Catalog.AddOption(new CatalogOptionDto(null, null, name, 1m, null))).Results.Single().Id!.Value;

    protected static T Ok<T>(T result) where T : CatalogResult
    {
        Assert.True(result.IsSuccess, $"{result.Status}: {result.Message}");
        return result;
    }

    private sealed class ContextFactory(DbContextOptions<SqliteOosDbContext> options) : IDbContextFactory<OosDbContext>
    {
        public OosDbContext CreateDbContext() => new SqliteOosDbContext(options);
    }
}
