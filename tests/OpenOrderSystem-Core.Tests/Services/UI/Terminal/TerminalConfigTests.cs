using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Devices;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Devices.V1.Printer;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Config;
using OpenOrderSystem.Core.Services.Devices;
using OpenOrderSystem.Core.Services.Ordering.Stages;
using OpenOrderSystem.Core.Services.UI.Terminal;

namespace OpenOrderSystem.Core.Tests.Services.UI.Terminal;

[Collection(ConfigStoreCacheCollection.Name)]
public sealed class TerminalConfigTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
    private DbContextOptions<SqliteOosDbContext> _options = null!;
    private SqliteOosDbContext _db = null!;
    private DatabaseConfigurationStore<SqliteOosDbContext> _store = null!;

    private Guid _mainChainId;
    private Guid _shadowChainId;
    private Guid _receivedId;
    private Guid _readyId;
    private Guid _printerId;
    private Guid _bridgeId;

    public async Task InitializeAsync()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options;
        _db = new SqliteOosDbContext(_options);
        await _db.Database.MigrateAsync();
        _store = new DatabaseConfigurationStore<SqliteOosDbContext>(_db, NullLogger<DatabaseConfigurationStore<SqliteOosDbContext>>.Instance);
        // The store's cache is static and every test uses the same key: writing it resets the cached value too.
        await _store.SetConfigurationAsync(UnenrolledTerminalConfigStore.ConfigKey, new Dictionary<string, JsonElement>());
        await SeedChainsAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        _connection.Dispose();
    }

    private sealed class Factory(Func<SqliteOosDbContext> create) : IDbContextFactory<OosDbContext>
    {
        public OosDbContext CreateDbContext() => create();
    }

    /// <summary>Main chain Received → Ready; a shadow chain "Board": "Waiting" anchored at Received, "Up" at Ready.</summary>
    private async Task SeedChainsAsync()
    {
        await using var db = new SqliteOosDbContext(_options);
        var main = new OrderStageHeader { Name = "Pickup" };
        var shadow = new OrderStageHeader { Name = "Board", ShadowOf = main };
        db.AddRange(main, shadow);
        await db.SaveChangesAsync();

        var received = new OrderStage { Name = "Received", HeaderId = main.Id, Flags = OrderStageFlags.IsInitial };
        var ready = new OrderStage { Name = "Ready", HeaderId = main.Id, Flags = OrderStageFlags.IsTerminal };
        var waiting = new OrderStage { Name = "Waiting", HeaderId = shadow.Id, Flags = OrderStageFlags.IsInitial };
        var up = new OrderStage { Name = "Up", HeaderId = shadow.Id, Flags = OrderStageFlags.IsTerminal };
        db.OrderStages.AddRange(received, ready, waiting, up);
        await db.SaveChangesAsync();

        received.NextStageId = ready.Id;
        ready.PreviousStageId = received.Id;
        waiting.NextStageId = up.Id;
        up.PreviousStageId = waiting.Id;
        waiting.ShadowAnchorStageId = received.Id;
        up.ShadowAnchorStageId = ready.Id;
        await db.SaveChangesAsync();

        (_mainChainId, _shadowChainId, _receivedId, _readyId) = (main.Id, shadow.Id, received.Id, ready.Id);

        // A print bridge with one printer: the bridge is a device but not a printer.
        var bridge = new DeviceHead { Key = "bridge-1", Name = "Bridge", DeviceType = "print-bridge" };
        var printer = new DeviceHead { Key = "printer-kitchen", Name = "Kitchen Printer", DeviceType = PrinterDeviceType.Key, Parent = bridge };
        db.Devices.AddRange(bridge, printer);
        await db.SaveChangesAsync();
        (_bridgeId, _printerId) = (bridge.Id, printer.Id);
    }

    private UnenrolledTerminalConfigStore NewUnenrolledStore() =>
        new(_store, NullLogger<UnenrolledTerminalConfigStore>.Instance, _clock);

    private Factory NewFactory() => new(() => new SqliteOosDbContext(_options));

    private TerminalConfigValidator NewValidator() =>
        new(new OrderStageService(NewFactory(), null!, NullLogger<OrderStageService>.Instance), new PrinterDirectory(NewFactory()));

    private TerminalConfig MainConfig() => new() { ChainId = _mainChainId };

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static string HashOf(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    private async Task<Dictionary<string, JsonElement>> RawEntriesAsync() =>
        await _store.GetConfigurationAsync<Dictionary<string, JsonElement>>(UnenrolledTerminalConfigStore.ConfigKey) ?? [];

    private async Task<UnenrolledTerminalConfigEntry?> RawEntryAsync(string token) =>
        (await RawEntriesAsync()).TryGetValue(HashOf(token), out var json)
            ? json.Deserialize<UnenrolledTerminalConfigEntry>(Web)
            : null;

    // ---- Unenrolled config store ----

    [Fact]
    public async Task Created_config_reads_back_by_its_token()
    {
        var configs = NewUnenrolledStore();
        var printerId = Guid.NewGuid();
        var config = MainConfig() with
        {
            Layout = new TerminalLayout(TerminalOrientation.Portrait, false),
            StageHues = new Dictionary<Guid, double> { [_receivedId] = 145 },
            DefaultPrinterId = printerId
        };

        var token = await configs.CreateAsync(config);

        Assert.True(UnenrolledTerminalConfigStore.IsWellFormed(token));
        var read = await configs.GetAsync(token);
        Assert.NotNull(read);
        Assert.Equal(_mainChainId, read.ChainId);
        Assert.Equal(TerminalOrientation.Portrait, read.Layout.Orientation);
        Assert.False(read.Layout.ShowHeader);
        Assert.Equal(145, read.StageHues[_receivedId]);
        Assert.Equal(printerId, read.DefaultPrinterId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF")] // Upper case is never handed out.
    [InlineData("0123456789abcdef0123456789abcdef")] // Well formed, but no such config.
    public async Task Unknown_or_malformed_tokens_find_nothing(string? token)
    {
        var configs = NewUnenrolledStore();

        Assert.Null(await configs.GetAsync(token));
        Assert.False(await configs.UpdateAsync(token, MainConfig()));
        await configs.DeleteAsync(token); // Doesn't throw.
    }

    [Fact]
    public async Task Last_seen_moves_forward_at_most_once_a_day()
    {
        var configs = NewUnenrolledStore();
        var token = await configs.CreateAsync(MainConfig());
        var created = (await RawEntryAsync(token))!.LastSeen;

        _clock.Advance(TimeSpan.FromHours(5)); // Same UTC day.
        await configs.GetAsync(token);
        Assert.Equal(created, (await RawEntryAsync(token))!.LastSeen);

        _clock.Advance(TimeSpan.FromDays(3));
        await configs.GetAsync(token);
        Assert.Equal(created.AddDays(3), (await RawEntryAsync(token))!.LastSeen);
    }

    [Fact]
    public async Task Prune_deletes_configs_unused_for_the_retention_period()
    {
        var configs = NewUnenrolledStore();
        var stale = await configs.CreateAsync(MainConfig());
        var used = await configs.CreateAsync(MainConfig());

        _clock.Advance(TimeSpan.FromDays(50));
        await configs.GetAsync(used);
        _clock.Advance(TimeSpan.FromDays(UnenrolledTerminalConfigStore.RetentionDays - 50 + 1));

        Assert.Equal(1, await configs.PruneAsync());
        Assert.Null(await configs.GetAsync(stale));
        Assert.NotNull(await configs.GetAsync(used));
    }

    [Fact]
    public async Task Update_replaces_and_delete_removes()
    {
        var configs = NewUnenrolledStore();
        var token = await configs.CreateAsync(MainConfig());

        var portrait = new TerminalLayout(TerminalOrientation.Portrait);
        Assert.True(await configs.UpdateAsync(token, MainConfig() with { Layout = portrait }));
        Assert.Equal(portrait, (await configs.GetAsync(token))!.Layout);

        await configs.DeleteAsync(token);
        Assert.Null(await configs.GetAsync(token));
    }

    [Fact]
    public async Task Tokens_are_never_stored()
    {
        var token = await NewUnenrolledStore().CreateAsync(MainConfig());

        var raw = await _store.GetConfigurationAsync(UnenrolledTerminalConfigStore.ConfigKey);

        Assert.DoesNotContain(token, raw);
        Assert.Contains(HashOf(token), raw);
    }

    [Fact]
    public async Task An_unreadable_entry_doesnt_take_the_others_with_it()
    {
        var configs = NewUnenrolledStore();
        var good = await configs.CreateAsync(MainConfig());

        // An entry whose config no longer parses, e.g. an enum member since renamed. (Unknown properties are
        // ignored, so a removed property wouldn't do.)
        var broken = new string('a', 32);
        var entries = await RawEntriesAsync();
        var lastSeen = _clock.GetUtcNow().ToString("yyyy-MM-dd");
        entries[HashOf(broken)] = JsonDocument.Parse(
            $$$"""{"config":{"chainId":"{{{_mainChainId}}}","layout":{"orientation":"Diagonal"}},"lastSeen":"{{{lastSeen}}}","createdAt":"2026-12-01T00:00:00Z"}""").RootElement;
        await _store.SetConfigurationAsync(UnenrolledTerminalConfigStore.ConfigKey, entries);

        Assert.Null(await configs.GetAsync(broken));
        var another = await configs.CreateAsync(MainConfig());

        Assert.NotNull(await configs.GetAsync(good));
        Assert.NotNull(await configs.GetAsync(another));
        Assert.Equal(3, (await RawEntriesAsync()).Count);

        // Age still removes it, along with the others.
        _clock.Advance(TimeSpan.FromDays(UnenrolledTerminalConfigStore.RetentionDays + 1));
        Assert.Equal(3, await configs.PruneAsync());
    }

    [Fact]
    public async Task Concurrent_creates_all_survive()
    {
        // Each store gets its own context, as each request would.
        var stores = Enumerable.Range(0, 8).Select(_ => new UnenrolledTerminalConfigStore(
            new DatabaseConfigurationStore<SqliteOosDbContext>(new SqliteOosDbContext(_options), NullLogger<DatabaseConfigurationStore<SqliteOosDbContext>>.Instance),
            NullLogger<UnenrolledTerminalConfigStore>.Instance, _clock)).ToList();

        var tokens = await Task.WhenAll(stores.Select(s => s.CreateAsync(MainConfig())));

        var configs = NewUnenrolledStore();
        foreach (var token in tokens)
            Assert.NotNull(await configs.GetAsync(token));
    }

    // ---- Validator ----

    [Fact]
    public async Task A_sensible_config_is_valid()
    {
        var config = MainConfig() with
        {
            StageHues = new Dictionary<Guid, double> { [_receivedId] = 145, [_readyId] = 0 }
        };

        Assert.Empty(await NewValidator().ValidateAsync(config));
    }

    [Fact]
    public async Task Validation_reports_each_problem_under_its_property()
    {
        var offChain = Guid.NewGuid();
        var config = new TerminalConfig
        {
            ChainId = Guid.NewGuid(),
            Layout = new TerminalLayout((TerminalOrientation)42),
            StageHues = new Dictionary<Guid, double> { [offChain] = 400 }
        };

        var errors = await NewValidator().ValidateAsync(config);

        Assert.Contains(nameof(TerminalConfig.ChainId), errors.Keys);
        Assert.Contains($"{nameof(TerminalConfig.Layout)}.{nameof(TerminalLayout.Orientation)}", errors.Keys);
        // Unknown chain, so membership can't be checked, but the hue is still out of range.
        Assert.Single(errors[$"{nameof(TerminalConfig.StageHues)}[{offChain}]"]);
    }

    [Fact]
    public async Task Validation_rejects_a_chain_that_breaks_the_chain_rules()
    {
        // One stage that is both first and last: the chain exists, but no terminal can follow it.
        Guid brokenId;
        await using (var db = new SqliteOosDbContext(_options))
        {
            var broken = new OrderStageHeader { Name = "Broken" };
            db.Add(broken);
            db.OrderStages.Add(new OrderStage { Name = "Only", Header = broken, Flags = OrderStageFlags.IsInitial | OrderStageFlags.IsTerminal });
            await db.SaveChangesAsync();
            brokenId = broken.Id;
        }

        var errors = await NewValidator().ValidateAsync(new TerminalConfig { ChainId = brokenId });

        var (key, messages) = Assert.Single(errors);
        Assert.Equal(nameof(TerminalConfig.ChainId), key);
        Assert.Contains(messages, m => m.Contains("'Broken' isn't set up correctly"));
    }

    [Fact]
    public async Task Validation_rejects_off_chain_stages()
    {
        var offChain = Guid.NewGuid();
        var config = MainConfig() with
        {
            StageHues = new Dictionary<Guid, double> { [offChain] = 10, [_receivedId] = 20 }
        };

        var errors = await NewValidator().ValidateAsync(config);

        var (key, messages) = Assert.Single(errors);
        Assert.Equal($"{nameof(TerminalConfig.StageHues)}[{offChain}]", key);
        Assert.Contains(messages, m => m.Contains("isn't on the chosen chain"));
    }

    [Fact]
    public async Task Resolve_drops_what_no_longer_applies()
    {
        var config = MainConfig() with
        {
            Layout = new TerminalLayout((TerminalOrientation)42, ShowHeader: false),
            StageHues = new Dictionary<Guid, double>
            {
                [_readyId] = 30,
                [Guid.NewGuid()] = 30,  // Stage since deleted.
                [_receivedId] = 360     // Out of range.
            }
        };

        var resolved = await NewValidator().ResolveAsync(config);

        Assert.NotNull(resolved);
        Assert.Equal([_readyId], resolved.Config.StageHues.Keys);
        Assert.Equal(new TerminalLayout(), resolved.Config.Layout);
    }

    [Fact]
    public async Task Actions_are_only_allowed_on_a_main_chain()
    {
        var validator = NewValidator();

        Assert.True((await validator.ResolveAsync(MainConfig()))!.ActionsAllowed);
        Assert.False((await validator.ResolveAsync(new TerminalConfig { ChainId = _shadowChainId }))!.ActionsAllowed);
        Assert.Null(await validator.ResolveAsync(new TerminalConfig { ChainId = Guid.NewGuid() }));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(359.99, true)]
    [InlineData(360, false)]
    [InlineData(-0.01, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void Hues_must_be_finite_and_under_360(double hue, bool valid) =>
        Assert.Equal(valid, StageHue.IsValid(hue));

    [Fact]
    public async Task A_default_printer_must_be_a_registered_printer()
    {
        var validator = NewValidator();

        Assert.Empty(await validator.ValidateAsync(MainConfig() with { DefaultPrinterId = _printerId }));
        Assert.Contains(nameof(TerminalConfig.DefaultPrinterId),
            (await validator.ValidateAsync(MainConfig() with { DefaultPrinterId = Guid.NewGuid() })).Keys);
        // A device, but not a printer.
        Assert.Contains(nameof(TerminalConfig.DefaultPrinterId),
            (await validator.ValidateAsync(MainConfig() with { DefaultPrinterId = _bridgeId })).Keys);
    }

    [Fact]
    public async Task Resolve_keeps_a_registered_printer_and_drops_a_removed_one()
    {
        var validator = NewValidator();

        Assert.Equal(_printerId, (await validator.ResolveAsync(MainConfig() with { DefaultPrinterId = _printerId }))!.Config.DefaultPrinterId);
        Assert.Null((await validator.ResolveAsync(MainConfig() with { DefaultPrinterId = Guid.NewGuid() }))!.Config.DefaultPrinterId);
    }

    [Fact]
    public async Task The_printer_directory_lists_printers_only()
    {
        var printers = await new PrinterDirectory(NewFactory()).ListAsync();

        var printer = Assert.Single(printers);
        Assert.Equal((_printerId, "printer-kitchen", "Kitchen Printer"), (printer.Id, printer.Key, printer.Name));
    }

    [Theory]
    [InlineData(null, null)]                         // No metadata.
    [InlineData("""{"ui:hue":145}""", 145.0)]
    [InlineData("""{"ui:hue":72.5}""", 72.5)]
    [InlineData("""{"ui:hue":360}""", null)]          // Out of range.
    [InlineData("""{"ui:hue":"145"}""", null)]        // Not a number.
    [InlineData("""{"other":1}""", null)]             // Some other key.
    public void A_stages_own_hue_comes_from_its_metadata(string? metadataJson, double? expected) =>
        Assert.Equal(expected, StageHue.FromMetadata(new OrderStage { Name = "Any", MetadataJson = metadataJson }));

    [Fact]
    public void Hues_render_as_css_whatever_the_culture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("145.5", StageHue.ToCss(145.5));
            Assert.Equal("145", StageHue.ToCss(145));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }
}
