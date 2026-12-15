using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Data.Providers;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.CartServices;
using OpenOrderSystem.Core.Services.Ordering.CartServices.Dto;
using OpenOrderSystem.Core.Services.Ordering.CartServices.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Placement;
using OpenOrderSystem.Core.Services.Ordering.Stages;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Interfaces;

namespace OpenOrderSystem.Core.Tests.Services.Ordering;

/// <summary>
/// Placement only accepts a main chain's initial stage as the entry stage. These tests stop placement right after
/// that check: a catalog with no snapshots makes an accepted entry stage fail with
/// <see cref="OrderPlacementStatus.SnapshotMissing"/>, which proves the stage check passed.
/// </summary>
public sealed class OrderPlacementEntryStageTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private DbContextOptions<SqliteOosDbContext> _options = null!;
    private OrderStageChainView _main = null!;
    private OrderStageChainView _shadow = null!;

    public async Task InitializeAsync()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<SqliteOosDbContext>().UseSqlite(_connection).Options;
        await using (var db = new SqliteOosDbContext(_options))
            await db.Database.MigrateAsync();

        var editor = new OrderStageChainEditor(NewFactory(), NullLogger<OrderStageChainEditor>.Instance);
        var main = await editor.SaveChainAsync(new OrderStageChainDraft(null, "Pickup", "", null,
            [new OrderStageDraft(null, "Received"), new OrderStageDraft(null, "Ready"), new OrderStageDraft(null, "Done")]));
        var stages = new OrderStageService(NewFactory(), null!, NullLogger<OrderStageService>.Instance);
        _main = (await stages.GetChainViewAsync(main.HeaderId!.Value))!;

        var shadow = await editor.SaveChainAsync(new OrderStageChainDraft(null, "Board", "", _main.Header.Id,
        [
            new OrderStageDraft(null, "Waiting", ShadowAnchorStageId: _main.Stages[1].Id),
            new OrderStageDraft(null, "Done", ShadowAnchorStageId: _main.Stages[2].Id)
        ]));
        _shadow = (await stages.GetChainViewAsync(shadow.HeaderId!.Value))!;
    }

    public Task DisposeAsync()
    {
        _connection.Dispose();
        return Task.CompletedTask;
    }

    private sealed class Factory(Func<SqliteOosDbContext> create) : IDbContextFactory<OosDbContext>
    {
        public OosDbContext CreateDbContext() => create();
    }

    private Factory NewFactory() => new(() => new SqliteOosDbContext(_options));

    private OrderPlacementService NewService()
    {
        var draft = new CartDraft
        {
            Customer = new CartCustomerInfo { Name = "Jane Doe" },
            Lines = [new CartDraftLine { ProductId = Guid.NewGuid(), ProductName = "Burger", VariantName = "Regular" }]
        };
        var cart = new Cart { DraftOrder = JsonSerializer.Serialize(draft) };

        var carts = Stub<ICartService>.Create(name => name == nameof(ICartService.GetAsync)
            ? Task.FromResult(CartLookupResult.Found(cart))
            : throw new NotSupportedException(name));
        var timekeeping = Stub<ITimekeepingService>.Create(name => name switch
        {
            nameof(ITimekeepingService.IsAcceptingOrdersAsync) => Task.FromResult(true),
            nameof(ITimekeepingService.ClaimHold) => new SlotHold(cart.Id, DateTimeOffset.UtcNow.AddMinutes(30), DateTimeOffset.UtcNow.AddMinutes(5)),
            nameof(ITimekeepingService.UnclaimHold) => null,
            _ => throw new NotSupportedException(name)
        });
        var catalog = Stub<IReadOnlyCatalog>.Create(name => name == nameof(IReadOnlyCatalog.FindProduct)
            ? Task.FromResult(new CatalogProductQueryResult { Status = CatalogResultStatus.NotFound })
            : throw new NotSupportedException(name));

        return new OrderPlacementService(carts, catalog, timekeeping, null!, null!, null!, NewFactory(), null!,
            NullLogger<OrderPlacementService>.Instance);
    }

    [Fact]
    public async Task Main_chain_initial_stage_is_accepted()
    {
        var result = await NewService().PlaceOrderAsync(Guid.NewGuid(), _main.Stages[0].Id, "test");
        Assert.Equal(OrderPlacementStatus.SnapshotMissing, result.Status);
    }

    [Fact]
    public async Task Later_main_chain_stage_is_rejected()
    {
        var result = await NewService().PlaceOrderAsync(Guid.NewGuid(), _main.Stages[1].Id, "test");
        Assert.Equal(OrderPlacementStatus.StageNotFound, result.Status);
    }

    [Fact]
    public async Task Shadow_chain_initial_stage_is_rejected()
    {
        var result = await NewService().PlaceOrderAsync(Guid.NewGuid(), _shadow.Stages[0].Id, "test");
        Assert.Equal(OrderPlacementStatus.StageNotFound, result.Status);
    }

    /// <summary>An interface stub that answers each call by method name.</summary>
    private class Stub<T> : DispatchProxy where T : class
    {
        private Func<string, object?> _answer = null!;

        public static T Create(Func<string, object?> answer)
        {
            var proxy = Create<T, Stub<T>>();
            ((Stub<T>)(object)proxy)._answer = answer;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args) => _answer(method!.Name);
    }
}
