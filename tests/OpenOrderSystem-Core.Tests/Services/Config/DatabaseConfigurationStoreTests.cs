using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Config;
using OpenOrderSystem.Core.Services.Config.Interfaces;

namespace OpenOrderSystem.Core.Tests.Services.Config;

public sealed class DatabaseConfigurationStoreTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<SqliteOosDbContext> _options;

    public DatabaseConfigurationStoreTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options;
        using var db = new SqliteOosDbContext(_options);
        db.Database.Migrate();
    }

    public void Dispose() => _connection.Dispose();

    /// <summary>A store on a fresh context, as a new DI scope would have.</summary>
    private DatabaseConfigurationStore<SqliteOosDbContext> NewStore() =>
        new(new SqliteOosDbContext(_options), NullLogger<DatabaseConfigurationStore<SqliteOosDbContext>>.Instance);

    [Fact]
    public async Task Setting_a_new_key_creates_it()
    {
        Assert.NotNull(await NewStore().SetConfigurationAsync("test:new_key", 42));

        Assert.Equal(42, await NewStore().GetConfigurationAsync<int>("test:new_key"));
    }

    [Fact]
    public async Task Setting_an_existing_key_updates_it()
    {
        await NewStore().SetConfigurationAsync("test:key", "first");

        var store = NewStore();
        Assert.NotNull(await store.SetConfigurationAsync("test:key", "second"));
        Assert.NotNull(await store.SetConfigurationAsync("test:key", "third"));

        Assert.Equal("third", await NewStore().GetConfigurationAsync<string>("test:key"));
    }

    [Fact]
    public async Task A_locked_key_is_only_overwritten_when_forced()
    {
        await NewStore().SetConfigurationAsync("test:locked", "original", new IConfigurationStore.SetConfigOptions(SetLocked: true));

        Assert.Null(await NewStore().SetConfigurationAsync("test:locked", "ignored"));
        Assert.Equal("original", await NewStore().GetConfigurationAsync<string>("test:locked"));

        Assert.NotNull(await NewStore().SetConfigurationAsync("test:locked", "forced", new IConfigurationStore.SetConfigOptions(ForceOverwrite: true)));
        Assert.Equal("forced", await NewStore().GetConfigurationAsync<string>("test:locked"));
    }

    [Fact]
    public async Task Setting_the_timezone_on_a_fresh_database_works()
    {
        await NewStore().SetLocalTimezone("America/Detroit");

        Assert.Equal("America/Detroit", await NewStore().GetLocalTimezoneId());
    }
}
