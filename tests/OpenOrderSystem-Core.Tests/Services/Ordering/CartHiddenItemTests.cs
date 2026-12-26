using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Ordering.CartServices;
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

    private async Task<CartLookupResult> AddToCart() =>
        await _carts.AddItemAsync((await _carts.CreateAsync()).Id, _product.Id!.Value, _variant, 1);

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
            "product" => await Catalog.UpdateProductFlags(_product.Id!.Value, set: ProductFlags.Hidden),
            "variant" => await Catalog.UpdateVariantFlags(_variant, set: VariantFlags.Hidden),
            _ => await Catalog.UpdateProductGroupFlags(_category, set: ProductGroupFlags.Hidden),
        };
        Ok(result);

        var added = await AddToCart();

        Assert.Equal(CartLookupStatus.Rejected, added.Status);
        Assert.Contains("not available", added.Message);
    }

    [Fact]
    public async Task An_archived_variant_is_not_found()
    {
        Ok(await Catalog.ArchiveVariant(_variant));

        Assert.Equal(CartLookupStatus.NotFound, (await AddToCart()).Status);
    }
}
