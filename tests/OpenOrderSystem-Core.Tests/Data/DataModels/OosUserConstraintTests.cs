using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2.Auth;
using OpenOrderSystem.Core.Data.Providers;

namespace OpenOrderSystem.Core.Tests.Data.DataModels;

/// <summary>
/// The service account check constraints on AspNetUsers (see OosDbContext.OnModelCreating), against a real
/// migrated SQLite database: an API key's account is a service account, and a service account has no password.
/// </summary>
public sealed class OosUserConstraintTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private DbContextOptions<SqliteOosDbContext> _options = null!;

    public async Task InitializeAsync()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options;
        await using var db = new SqliteOosDbContext(_options);
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        _connection.Dispose();
        return Task.CompletedTask;
    }

    private static ApiKey NewKey(string id = "k1234567") => new()
    {
        Id = id,
        SecretHash = new string('0', 64),
        Name = "Kiosk bridge",
        CreatedAt = DateTimeOffset.UtcNow,
        CreatedById = "someone",
    };

    [Fact]
    public async Task A_service_account_with_a_key_and_no_password_is_saved()
    {
        await using var db = new SqliteOosDbContext(_options);
        db.Users.Add(OosUser.CreateSystemUser(NewKey()));

        await db.SaveChangesAsync();

        Assert.Equal(1, await db.Users.CountAsync(u => u.ApiKeyId != null));
    }

    [Fact]
    public async Task An_ordinary_account_with_a_password_is_saved()
    {
        await using var db = new SqliteOosDbContext(_options);
        db.Users.Add(new OosUser { UserName = "staff", PasswordHash = "hash" });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_service_account_with_a_password_is_refused()
    {
        await using var db = new SqliteOosDbContext(_options);
        var user = OosUser.CreateSystemUser(NewKey());
        user.PasswordHash = "hash";
        db.Users.Add(user);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_User_ServiceNoPassword", ex.InnerException?.Message);
    }

    [Fact]
    public async Task A_key_on_an_ordinary_account_is_refused()
    {
        await using var db = new SqliteOosDbContext(_options);
        var user = OosUser.CreateSystemUser(NewKey());
        db.Users.Add(user);
        // Flags has no public setter; set it the way a hand edit or a future bug would.
        db.Entry(user).Property(u => u.Flags).CurrentValue = UserFlags.None;

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_User_KeyIsService", ex.InnerException?.Message);
    }
}
