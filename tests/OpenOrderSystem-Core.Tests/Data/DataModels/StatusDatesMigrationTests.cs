using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Data.Providers;

namespace OpenOrderSystem.Core.Tests.Data.DataModels;

/// <summary>
/// The StatusDatesAndTags migration replaces the catalog's Flags columns with dates and tags. What was hidden must
/// stay hidden, in both directions.
/// </summary>
public sealed class StatusDatesMigrationTests : IAsyncLifetime
{
    private const string Before = "AddOptionMetadata";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private SqliteOosDbContext _db = null!;
    private IMigrator _migrator = null!;

    public async Task InitializeAsync()
    {
        _connection.Open();
        _db = new SqliteOosDbContext(new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options);
        _migrator = _db.GetService<IMigrator>();
        await _migrator.MigrateAsync(Before);
        await _db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "Products" ("Id", "Name", "Flags") VALUES
                ('00000000-0000-0000-0000-000000000001', 'Plain', 0),
                ('00000000-0000-0000-0000-000000000002', 'OutOfStock', 1),
                ('00000000-0000-0000-0000-000000000003', 'Hidden', 2),
                ('00000000-0000-0000-0000-000000000004', 'Marked', 12);
            INSERT INTO "Variants" ("Id", "Name", "Price", "ProductId", "Flags") VALUES
                ('00000000-0000-0000-0000-000000000011', 'Hidden', '1', '00000000-0000-0000-0000-000000000001', 1);
            INSERT INTO "ProductGroups" ("Id", "Name", "Description", "SortPriority", "Flags") VALUES
                ('00000000-0000-0000-0000-000000000021', 'Hidden', '', 0, 1);
            INSERT INTO "Options" ("Id", "Name", "PriceDelta", "Flags") VALUES
                ('00000000-0000-0000-0000-000000000031', 'OutOfStock', '0', 1),
                ('00000000-0000-0000-0000-000000000032', 'Hidden', '0', 2),
                ('00000000-0000-0000-0000-000000000033', 'Disabled', '0', 4);
            """);
        await _migrator.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        _connection.Dispose();
    }

    [Fact]
    public async Task Flags_become_permanent_dates_and_tags()
    {
        var products = await _db.Products.AsNoTracking().ToDictionaryAsync(p => p.Name);
        Assert.Null(products["Plain"].HiddenUntilUtc);
        Assert.Null(products["Plain"].OutOfStockUntilUtc);
        Assert.Equal(ICatalogEntry.Permanent, products["OutOfStock"].OutOfStockUntilUtc);
        Assert.Null(products["OutOfStock"].HiddenUntilUtc);
        Assert.Equal(ICatalogEntry.Permanent, products["Hidden"].HiddenUntilUtc);
        Assert.Equal(["core.highlighted", "core.on_special"], products["Marked"].Tags.Select(t => t.Key).Order());
        Assert.Equal(ICatalogEntry.Permanent, (await _db.Variants.AsNoTracking().SingleAsync()).HiddenUntilUtc);
        Assert.Equal(ICatalogEntry.Permanent, (await _db.ProductGroups.AsNoTracking().SingleAsync()).HiddenUntilUtc);

        var options = await _db.Options.AsNoTracking().ToDictionaryAsync(o => o.Name);
        Assert.Equal(ICatalogEntry.Permanent, options["OutOfStock"].OutOfStockUntilUtc);
        Assert.Equal(ICatalogEntry.Permanent, options["Hidden"].HiddenUntilUtc);
        Assert.NotNull(options["Disabled"].ArchivedUtc);
        Assert.Null(options["Hidden"].ArchivedUtc);
    }

    [Fact]
    public async Task Rolling_back_restores_the_flags_and_hides_internal_items()
    {
        var plain = await _db.Products.SingleAsync(p => p.Name == "Plain");
        plain.InternalUntilUtc = ICatalogEntry.Permanent;
        await _db.SaveChangesAsync();

        await _migrator.MigrateAsync(Before);

        Assert.Equal(["Hidden=2", "Marked=12", "OutOfStock=1", "Plain=2"], await Flags("Products"));
        Assert.Equal(["Hidden=1"], await Flags("Variants"));
        Assert.Equal(["Hidden=1"], await Flags("ProductGroups"));
        Assert.Equal(["Disabled=0", "Hidden=2", "OutOfStock=1"], await Flags("Options"));
    }

    private async Task<List<string>> Flags(string table) => await _db.Database
        .SqlQueryRaw<string>($"""SELECT "Name" || '=' || "Flags" AS "Value" FROM "{table}" ORDER BY "Name" """)
        .ToListAsync();
}
