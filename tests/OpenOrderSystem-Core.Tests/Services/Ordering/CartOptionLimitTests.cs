using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Ordering.CartServices;
using OpenOrderSystem.Core.Services.Ordering.CartServices.Dto;
using OpenOrderSystem.Core.Tests.Services.Catalog;

namespace OpenOrderSystem.Core.Tests.Services.Ordering;

/// <summary>An item can't get more options from a group than the group allows.</summary>
public sealed class CartOptionLimitTests : CatalogTestBase
{
    private CartService _carts = null!;
    private Guid _group, _bun, _brioche, _rye, _lettuce;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        _carts = new CartService(new CartCacheService(Factory, NullLogger<CartCacheService>.Instance, scopes),
            Factory, Catalog, NullLogger<CartService>.Instance);
        _group = Ok(await Catalog.AddGroup(NewGroup("Bread") with { MaxSelections = 1 }, CatalogGroupType.Option)).Results.Single().Id!.Value;
        _bun = await Option("Bun", _group);
        _brioche = await Option("Brioche", _group);
        _rye = await Option("Rye", _group);
        _lettuce = await Option("Lettuce", null);
    }

    private async Task<Guid> Option(string name, Guid? group) =>
        Ok(await Catalog.AddOption(new CatalogOptionDto(null, group, name, 1m))).Results.Single().Id!.Value;

    private static CartLineOptionRequest Want(Guid option, decimal quantity = 1m) => new() { OptionId = option, Quantity = quantity };

    private static CartLineOptionRequest Without(Guid option) => new() { OptionId = option, SelectionState = OptionSelectionState.Removed };

    /// <summary>Chooses options on a burger that comes with the given ones and offers the rest.</summary>
    private async Task<CartLookupResult> Choose(Guid[] included, params CartLineOptionRequest[] wanted)
    {
        List<CatalogProductOptionDto> links = [.. new[] { _bun, _brioche, _rye, _lettuce }.Select(o => new CatalogProductOptionDto(null, o,
            included.Contains(o) ? ProductOptionDefaultState.Included : ProductOptionDefaultState.Optional, null))];
        var burger = await Add(NewProduct("Burger", NewVariant("Single", 8m)) with { Options = links });
        var cart = (await _carts.AddItemAsync((await _carts.CreateAsync(false)).Id, burger.Id!.Value, burger.Variants!.Single().Id!.Value, 1)).Cart!;
        var line = JsonSerializer.Deserialize<CartDraft>(cart.DraftOrder)!.Lines.Single().LineId;
        return await _carts.SetLineOptionsAsync(cart.Id, line, wanted);
    }

    [Fact]
    public async Task One_too_many_is_rejected_and_says_why()
    {
        var result = await Choose([_bun], Want(_brioche));

        Assert.Equal(CartLookupStatus.Rejected, result.Status);
        Assert.Equal("Burger can have up to 1 from Bread. Remove one to add another.", result.Message);
    }

    [Fact]
    public async Task An_included_option_can_be_swapped() =>
        Assert.Equal(CartLookupStatus.Found, (await Choose([_bun], Without(_bun), Want(_brioche))).Status);

    [Fact]
    public async Task The_limit_counts_options_and_not_their_quantity() =>
        Assert.Equal(CartLookupStatus.Found, (await Choose([], Want(_brioche, 2m))).Status);

    [Fact]
    public async Task Options_outside_the_group_dont_count() =>
        Assert.Equal(CartLookupStatus.Found, (await Choose([_bun], Want(_lettuce))).Status);

    [Fact]
    public async Task What_an_item_comes_with_is_always_allowed()
    {
        Assert.Equal(CartLookupStatus.Found, (await Choose([_bun, _brioche], Want(_lettuce))).Status);
        Assert.Equal(CartLookupStatus.Rejected, (await Choose([_bun, _brioche], Want(_rye))).Status);
    }

    [Fact]
    public async Task Without_a_limit_any_number_is_allowed()
    {
        Ok(await Catalog.UpdateGroup(ById(_group), CatalogGroupType.Option, CatalogClearFields.MaxSelections));

        Assert.Equal(CartLookupStatus.Found, (await Choose([_bun], Want(_brioche), Want(_rye))).Status);
    }
}
