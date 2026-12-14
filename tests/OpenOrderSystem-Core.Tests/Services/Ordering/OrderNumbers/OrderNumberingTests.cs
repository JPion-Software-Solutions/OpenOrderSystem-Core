using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Config;
using OpenOrderSystem.Core.Services.Ordering;
using OpenOrderSystem.Core.Services.Ordering.OrderNumbers;

namespace OpenOrderSystem.Core.Tests.Services.Ordering.OrderNumbers;

[Collection(ConfigStoreCacheCollection.Name)]
public sealed class OrderNumberingTests
{
    private static readonly DateOnly SetupDay = new(2026, 11, 3);

    [Fact]
    public void Business_day_zero_is_day_index_zero()
    {
        var numbering = new OrderNumbering(SetupDay);

        Assert.Equal((1, 999), numbering.RangeFor(SetupDay));
        Assert.Equal((26_001, 26_999), numbering.RangeFor(SetupDay.AddDays(26)));
        Assert.Equal(SetupDay.AddDays(26), numbering.BusinessDayOf(26_042));
        Assert.Equal(42, OrderNumber.SequenceOf(26_042));
    }

    [Fact]
    public void A_day_before_business_day_zero_is_out_of_range()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OrderNumbering(SetupDay).RangeFor(SetupDay.AddDays(-1)));
    }

    [Fact]
    public async Task Loads_the_stored_business_day_zero_or_falls_back_to_the_default()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(connection).Options;
        await using var db = new SqliteOosDbContext(options);
        await db.Database.MigrateAsync();
        var store = new DatabaseConfigurationStore<SqliteOosDbContext>(db, NullLogger<DatabaseConfigurationStore<SqliteOosDbContext>>.Instance);

        Assert.Equal(OrderingConfigKeys.DefaultBusinessDayZero, (await OrderNumbering.LoadAsync(store)).BusinessDayZero);

        await store.SetConfigurationAsync(OrderingConfigKeys.BusinessDayZero, SetupDay);
        try
        {
            Assert.Equal(SetupDay, (await OrderNumbering.LoadAsync(store)).BusinessDayZero);
        }
        finally
        {
            // The config store's cache is shared across tests; put the fallback back for the others.
            await store.SetConfigurationAsync(OrderingConfigKeys.BusinessDayZero, OrderingConfigKeys.DefaultBusinessDayZero);
        }
    }
}
