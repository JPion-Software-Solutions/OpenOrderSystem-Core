using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OpenOrderSystem.Core.Data.Providers;

namespace OpenOrderSystem.Core.Tests.Data.DataModels;

/// <summary>
/// The ArchiveDatesAndHiddenFlags migration replaces Products.IsArchived with ArchivedUtc. Products archived
/// before it must stay archived, in both directions.
/// </summary>
public sealed class ArchiveDatesMigrationTests : IDisposable
{
    private const string Before = "AddServiceAccountConstraints";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly SqliteOosDbContext _db;

    public ArchiveDatesMigrationTests()
    {
        _connection.Open();
        _db = new SqliteOosDbContext(new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private async Task<Dictionary<string, bool>> SeedAndMigrateUp()
    {
        var migrator = _db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before);
        await _db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "Products" ("Id", "Name", "Flags", "IsArchived") VALUES
                ('00000000-0000-0000-0000-000000000001', 'Active', 0, 0),
                ('00000000-0000-0000-0000-000000000002', 'Archived', 0, 1);
            """);
        // On to the latest, because the model can only read that schema.
        await migrator.MigrateAsync();
        return await _db.Products.AsNoTracking().ToDictionaryAsync(p => p.Name, p => p.ArchivedUtc.HasValue);
    }

    [Fact]
    public async Task Archived_products_stay_archived_and_get_the_migration_date()
    {
        var archived = await SeedAndMigrateUp();

        Assert.Equal(new Dictionary<string, bool> { ["Active"] = false, ["Archived"] = true }, archived);
        var date = (await _db.Products.AsNoTracking().SingleAsync(p => p.Name == "Archived")).ArchivedUtc!.Value;
        Assert.Equal(TimeSpan.Zero, date.Offset);
        Assert.InRange(date, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
    }

    [Fact]
    public async Task Rolling_back_keeps_archived_products_archived()
    {
        await SeedAndMigrateUp();

        await _db.GetService<IMigrator>().MigrateAsync(Before);

        var names = await _db.Database
            .SqlQueryRaw<string>("""SELECT "Name" AS "Value" FROM "Products" WHERE "IsArchived" = 1""")
            .ToListAsync();
        Assert.Equal(["Archived"], names);
    }
}
