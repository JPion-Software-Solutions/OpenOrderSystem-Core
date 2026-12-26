using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Ordering.CartServices;
using OpenOrderSystem.Core.Services.Ordering.CartServices.Dto;
using OpenOrderSystem.Core.Tests.Services.Catalog;

namespace OpenOrderSystem.Core.Tests.Services.Ordering;

/// <summary>
/// Hidden items can't be added to a cart, and the customer is told why instead of getting a bare "not found".
/// </summary>
public sealed class CartHiddenItemTests : CatalogTestBase
{
    private CartService _carts = null!;
    private CatalogProductDto _product = null!;
    private Guid _category;
    private Guid _variant;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        _carts = new CartService(new CartCacheService(Factory, NullLogger<CartCacheService>.Instance, scopes),
            Factory, Catalog, NullLogger<CartService>.Instance);
        _category = await AddCategory("Pizzas");
        _product = await Add(NewProduct("Cheese", NewVariant("Large", 12m)) with { CatalogProductGroup = ById(_category) });
        _variant = _product.Variants!.Single().Id!.Value;
    }

    private async Task<CartLookupResult> AddToCart(bool staff = false) =>
        await _carts.AddItemAsync((await _carts.CreateAsync(staff)).Id, _product.Id!.Value, _variant, 1);

    [Fact]
    public async Task A_visible_item_is_added() => Assert.Equal(CartLookupStatus.Found, (await AddToCart()).Status);

    [Theory]
    [InlineData("product")]
    [InlineData("variant")]
    [InlineData("category")]
    public async Task A_hidden_item_is_rejected_as_not_available(string hidden)
    {
        CatalogResult result = hidden switch
        {
            "product" => await Catalog.SetStatus(CatalogItemType.Product, _product.Id!.Value, CatalogStatus.Hidden, ICatalogEntry.Permanent),
            "variant" => await Catalog.SetStatus(CatalogItemType.Variant, _variant, CatalogStatus.Hidden, ICatalogEntry.Permanent),
            _ => await Catalog.SetProductGroupStatus(_category, CatalogStatus.Hidden, ICatalogEntry.Permanent),
        };
        Ok(result);

        var added = await AddToCart();

        Assert.Equal(CartLookupStatus.Rejected, added.Status);
        Assert.Contains("not available", added.Message);
        Assert.Equal(CartLookupStatus.Rejected, (await AddToCart(staff: true)).Status);
    }

    [Theory]
    [InlineData("product")]
    [InlineData("variant")]
    [InlineData("category")]
    public async Task An_internal_item_goes_in_staff_carts_only(string target)
    {
        var until = DateTimeOffset.UtcNow.AddDays(1);
        Ok(target switch
        {
            "product" => await Catalog.SetStatus(CatalogItemType.Product, _product.Id!.Value, CatalogStatus.InternalOnly, until),
            "variant" => await Catalog.SetStatus(CatalogItemType.Variant, _variant, CatalogStatus.InternalOnly, until),
            _ => await Catalog.SetProductGroupStatus(_category, CatalogStatus.InternalOnly, until),
        });

        var customer = await AddToCart();

        Assert.Equal(CartLookupStatus.Rejected, customer.Status);
        Assert.DoesNotContain("Cheese", customer.Message);
        Assert.Equal(CartLookupStatus.Found, (await AddToCart(staff: true)).Status);
        await EndStatuses();
        Assert.Equal(CartLookupStatus.Found, (await AddToCart()).Status);
    }

    [Theory]
    [InlineData(CatalogItemType.Product)]
    [InlineData(CatalogItemType.Variant)]
    public async Task An_out_of_stock_item_is_rejected_until_it_is_back(CatalogItemType type)
    {
        var id = type == CatalogItemType.Product ? _product.Id!.Value : _variant;
        Ok(await Catalog.SetStatus(type, id, CatalogStatus.OutOfStock, DateTimeOffset.UtcNow.AddHours(3)));

        var added = await AddToCart(staff: true);

        Assert.Equal(CartLookupStatus.Rejected, added.Status);
        Assert.Contains("out of stock", added.Message);
        await EndStatuses();
        Assert.Equal(CartLookupStatus.Found, (await AddToCart()).Status);
    }

    [Fact]
    public async Task An_internal_option_can_only_be_added_by_staff()
    {
        var option = await AddOption("Test sauce");
        Ok(await Catalog.UpdateProduct(new CatalogProductDto(_product.Id, null, null, null, null, null, [new(null, option, null, null)], null, null, null)));
        Ok(await Catalog.SetStatus(CatalogItemType.Option, option, CatalogStatus.InternalOnly, ICatalogEntry.Permanent));

        Assert.Equal(CartLookupStatus.Rejected, await Choose(staff: false));
        Assert.Equal(CartLookupStatus.Found, await Choose(staff: true));

        async Task<CartLookupStatus> Choose(bool staff)
        {
            var cart = (await AddToCart(staff)).Cart!;
            var line = JsonSerializer.Deserialize<CartDraft>(cart.DraftOrder)!.Lines.Single().LineId;
            return (await _carts.SetLineOptionsAsync(cart.Id, line, [new CartLineOptionRequest { OptionId = option }])).Status;
        }
    }

    [Fact]
    public async Task An_archived_variant_is_not_found()
    {
        Ok(await Catalog.ArchiveVariant(_variant));

        Assert.Equal(CartLookupStatus.NotFound, (await AddToCart()).Status);
    }
}
