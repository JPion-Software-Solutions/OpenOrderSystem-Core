using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Catalog.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.CartServices.Dto;
using OpenOrderSystem.Core.Services.Ordering.CartServices.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.CartServices;

/// <summary>
/// Default scoped implementation of <see cref="ICartService"/>.
/// </summary>
public class CartService : ICartService
{
    private readonly ICartCacheService _cache;
    private readonly IDbContextFactory<OosDbContext> _contextFactory;
    private readonly IReadOnlyCatalog _catalog;
    private readonly ILogger<CartService> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="CartService"/>.
    /// </summary>
    public CartService(
        ICartCacheService cache,
        IDbContextFactory<OosDbContext> contextFactory,
        IReadOnlyCatalog catalog,
        ILogger<CartService> logger)
    {
        _cache = cache;
        _contextFactory = contextFactory;
        _catalog = catalog;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<Cart> CreateAsync(bool allowInternalItems = false)
    {
        var cart = new Cart
        {
            Id = Guid.NewGuid(),
            AllowInternalItems = allowInternalItems,
            CreatedAt = DateTimeOffset.UtcNow,
            LastActive = DateTimeOffset.UtcNow
        };

        await using var db = await _contextFactory.CreateDbContextAsync();
        db.Carts.Add(cart);
        await db.SaveChangesAsync();

        _cache.UpdateCache(cart);

        _logger.LogDebug("Created cart '{CartId}'.", cart.Id);

        return cart;
    }

    /// <inheritdoc/>
    public Task<CartLookupResult> GetAsync(Guid cartId)
        => _cache.GetAsync(cartId);

    /// <inheritdoc/>
    public async Task<CartLookupResult> SetOrderNumberAsync(Guid cartId, int orderNumber)
    {
        var lookup = await _cache.GetAsync(cartId);

        if (lookup.Status == CartLookupStatus.NotFound)
            return CartLookupResult.NotFound();

        if (lookup.Status == CartLookupStatus.Disposed)
            return lookup;

        var cart = lookup.Cart!;
        cart.OrderConfirmation = orderNumber;

        await using var db = await _contextFactory.CreateDbContextAsync();
        db.Carts.Update(cart);
        await db.SaveChangesAsync();

        _cache.UpdateCache(cart);

        _logger.LogDebug("Cart '{CartId}' — order number set to '{OrderNumber}'.", cartId, orderNumber);

        return CartLookupResult.Found(cart);
    }

    /// <inheritdoc/>
    public async Task<CartLookupResult> DisposeAsync(Guid cartId)
    {
        var lookup = await _cache.GetAsync(cartId);

        if (lookup.Status == CartLookupStatus.NotFound)
            return CartLookupResult.NotFound();

        if (lookup.Status == CartLookupStatus.Disposed)
            return lookup;

        var cart = lookup.Cart!;
        cart.IsDisposed = true;
        cart.LastActive = DateTimeOffset.UtcNow;

        await using var db = await _contextFactory.CreateDbContextAsync();
        db.Carts.Update(cart);
        await db.SaveChangesAsync();

        _cache.UpdateCache(cart);

        _logger.LogDebug("Cart '{CartId}' disposed.", cartId);

        return CartLookupResult.Disposed(cart);
    }

    /// <inheritdoc/>
    public async Task<CartLookupResult> AddItemAsync(Guid cartId, Guid productId, Guid variantId, int quantity, string? lineComments = null)
    {
        var lookup = await _cache.GetAsync(cartId);

        if (lookup.Status != CartLookupStatus.Found)
            return lookup;

        if (quantity < 1)
            return CartLookupResult.Rejected(lookup.Cart!, "Quantity must be at least 1.");

        var productResult = await _catalog.FindProduct(productId,
            ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeOptions
            | ProductLocatorFlags.IncludeHidden | ProductLocatorFlags.IncludeInternal);
        var product = productResult.Results.SingleOrDefault();
        var variant = product?.Variants?.FirstOrDefault(v => v.Id == variantId);

        if (!productResult.IsSuccess || product is null || variant is null)
        {
            _logger.LogWarning("Cart '{CartId}' — AddItemAsync: variant '{VariantId}' on product '{ProductId}' not found in catalog.",
                cartId, variantId, productId);
            return CartLookupResult.NotFound();
        }

        var reason = UnavailableReason(product.Name, product.Status, lookup.Cart!, product.HiddenByGroup, product.InternalByGroup)
                     ?? UnavailableReason($"{product.Name} ({variant.Name})", variant.Status, lookup.Cart!);
        if (reason is not null)
            return CartLookupResult.Rejected(lookup.Cart!, reason);

        var draft = DeserializeDraft(lookup.Cart!);

        // Every option the product includes by default starts on the line, so the line always
        // describes the full build and customers can only remove or adjust defaults, not drop them silently.
        draft.Lines.Add(new CartDraftLine
        {
            ProductId = productId,
            VariantId = variantId,
            ProductName = product.Name ?? string.Empty,
            VariantName = variant.Name ?? string.Empty,
            BasePrice = variant.Price ?? 0m,
            Quantity = quantity,
            LineComments = lineComments,
            SelectedOptions = (product.Options ?? [])
                .Where(l => l.DefaultState == ProductOptionDefaultState.Included)
                .Select(l => ToDraftOption(l, OptionSelectionState.Included, 1.0m))
                .ToList()
        });

        _logger.LogDebug("Cart '{CartId}' — added line for variant '{VariantId}'.", cartId, variantId);

        return await SaveDraftAsync(lookup.Cart!, draft);
    }

    /// <inheritdoc/>
    public async Task<CartLookupResult> RemoveItemAsync(Guid cartId, Guid lineId)
    {
        var lookup = await _cache.GetAsync(cartId);

        if (lookup.Status != CartLookupStatus.Found)
            return lookup;

        var draft = DeserializeDraft(lookup.Cart!);
        var removed = draft.Lines.RemoveAll(l => l.LineId == lineId);

        if (removed == 0)
        {
            _logger.LogWarning("Cart '{CartId}' — RemoveItemAsync found no line with id '{LineId}'.", cartId, lineId);
            return CartLookupResult.NotFound();
        }

        _logger.LogDebug("Cart '{CartId}' — removed line '{LineId}'.", cartId, lineId);

        return await SaveDraftAsync(lookup.Cart!, draft);
    }

    /// <inheritdoc/>
    public async Task<CartLookupResult> UpdateItemAsync(Guid cartId, Guid lineId, int? quantity, string? lineComments)
    {
        var lookup = await _cache.GetAsync(cartId);

        if (lookup.Status != CartLookupStatus.Found)
            return lookup;

        var draft = DeserializeDraft(lookup.Cart!);
        var line = draft.Lines.FirstOrDefault(l => l.LineId == lineId);

        if (line is null)
        {
            _logger.LogWarning("Cart '{CartId}' — UpdateItemAsync found no line with id '{LineId}'.", cartId, lineId);
            return CartLookupResult.NotFound();
        }

        if (quantity < 1)
            return CartLookupResult.Rejected(lookup.Cart!, "Quantity must be at least 1.");

        if (quantity.HasValue)
            line.Quantity = quantity.Value;

        if (lineComments is not null)
            line.LineComments = lineComments;

        _logger.LogDebug("Cart '{CartId}' — updated line '{LineId}'.", cartId, lineId);

        return await SaveDraftAsync(lookup.Cart!, draft);
    }

    /// <inheritdoc/>
    public async Task<CartLookupResult> SetLineOptionsAsync(Guid cartId, Guid lineId, IEnumerable<CartLineOptionRequest> options)
    {
        var lookup = await _cache.GetAsync(cartId);

        if (lookup.Status != CartLookupStatus.Found)
            return lookup;

        var draft = DeserializeDraft(lookup.Cart!);
        var line = draft.Lines.FirstOrDefault(l => l.LineId == lineId);

        if (line is null)
        {
            _logger.LogWarning("Cart '{CartId}' — SetLineOptionsAsync found no line with id '{LineId}'.", cartId, lineId);
            return CartLookupResult.NotFound();
        }

        var requests = options.ToList();

        if (requests.Select(r => r.OptionId).Distinct().Count() != requests.Count)
            return CartLookupResult.Rejected(lookup.Cart!, "Each option may only appear once.");
        if (requests.Any(r => r.Quantity < 0m))
            return CartLookupResult.Rejected(lookup.Cart!, "Option quantity cannot be negative.");

        // Selection state and pricing come from the product's option links, never from the request.
        var productResult = await _catalog.FindProduct(line.ProductId, ProductLocatorFlags.IncludeOptions
            | ProductLocatorFlags.IncludeHidden | ProductLocatorFlags.IncludeInternal);
        var product = productResult.Results.SingleOrDefault();
        if (!productResult.IsSuccess || product is null)
            return CartLookupResult.Rejected(lookup.Cart!, $"{line.ProductName} is no longer available.");

        var links = (product.Options ?? []).Where(l => l.OptionId.HasValue).ToDictionary(l => l.OptionId!.Value);
        var requested = requests.ToDictionary(r => r.OptionId);

        var unlinked = requests.FirstOrDefault(r => !links.ContainsKey(r.OptionId));
        if (unlinked is not null)
        {
            _logger.LogWarning("Cart '{CartId}' — SetLineOptionsAsync: option '{OptionId}' is not offered on product '{ProductId}'.",
                cartId, unlinked.OptionId, line.ProductId);
            return CartLookupResult.Rejected(lookup.Cart!, $"That option is not available on {line.ProductName}.");
        }

        var selected = new List<CartDraftOption>();
        foreach (var link in links.Values)
        {
            requested.TryGetValue(link.OptionId!.Value, out var request);
            var removing = request is not null && (request.SelectionState == OptionSelectionState.Removed || request.Quantity == 0m);

            if (link.DefaultState == ProductOptionDefaultState.Included)
            {
                // Defaults are always on the line: kept (optionally light/extra) or explicitly removed.
                selected.Add(removing
                    ? ToDraftOption(link, OptionSelectionState.Removed, 0m)
                    : ToDraftOption(link, OptionSelectionState.Included, request?.Quantity ?? 1.0m));
                continue;
            }

            if (request is null)
                continue;
            if (removing)
                return CartLookupResult.Rejected(lookup.Cart!, $"{link.Option?.Name} is not included on {line.ProductName}, so it cannot be removed.");
            if (UnavailableReason(link.Option?.Name, link.Option?.Status, lookup.Cart!) is { } reason)
                return CartLookupResult.Rejected(lookup.Cart!, reason);

            selected.Add(ToDraftOption(link, OptionSelectionState.Added, request.Quantity));
        }

        if (await OverLimitReasonAsync(line.ProductName, links, selected) is { } overLimit)
            return CartLookupResult.Rejected(lookup.Cart!, overLimit);

        line.SelectedOptions = selected;

        _logger.LogDebug("Cart '{CartId}' — set {Count} option(s) on line '{LineId}'.", cartId, selected.Count, lineId);

        return await SaveDraftAsync(lookup.Cart!, draft);
    }

    /// <inheritdoc/>
    public async Task<CartLookupResult> UpdateCartMetadataAsync(Guid cartId, CartCustomerInfo? customer = null, string? orderComments = null, DateTimeOffset? requestedTimeSlot = null, CartMetadataResetFlags resetFields = CartMetadataResetFlags.None)
    {
        var lookup = await _cache.GetAsync(cartId);

        if (lookup.Status != CartLookupStatus.Found)
            return lookup;

        var draft = DeserializeDraft(lookup.Cart!);

        if (customer is not null || resetFields.HasFlag(CartMetadataResetFlags.Customer))
            draft.Customer = customer;

        if (orderComments is not null || resetFields.HasFlag(CartMetadataResetFlags.OrderComments))
            draft.OrderComments = orderComments;

        if (requestedTimeSlot is not null || resetFields.HasFlag(CartMetadataResetFlags.RequestedTimeSlot))
            draft.RequestedTimeSlot = requestedTimeSlot;

        _logger.LogDebug("Cart '{CartId}' — metadata updated.", cartId);

        return await SaveDraftAsync(lookup.Cart!, draft);
    }

    /// <summary>
    /// Says which option group has more on the line than it allows, or returns null. What a product comes with is always
    /// fine, even if that is over the limit; only adding to it isn't.
    /// </summary>
    private async Task<string?> OverLimitReasonAsync(string productName, Dictionary<Guid, CatalogProductOptionDto> links, List<CartDraftOption> selected)
    {
        var chosen = selected.Where(o => o.SelectionState != OptionSelectionState.Removed)
            .GroupBy(o => links[o.OptionId].Option?.GroupId)
            .Where(g => g.Key is not null && g.Any(o => o.SelectionState == OptionSelectionState.Added))
            .ToDictionary(g => g.Key!.Value, g => g.Count());
        if (chosen.Count == 0) return null;

        var groups = await _catalog.ListGroups(CatalogGroupType.Option);
        // Without the limits there is no telling whether the choice is allowed.
        if (!groups.IsSuccess) return "The options couldn't be checked. Please try again.";

        var over = groups.Results.FirstOrDefault(g => g.MaxSelections is { } max && chosen.GetValueOrDefault(g.Id!.Value) > max);
        return over is null ? null : $"{productName} can have up to {over.MaxSelections} from {over.Name}. Remove one to add another.";
    }

    /// <summary>
    /// Freezes a catalog option link onto a draft line. <see cref="CartDraftOption.Delta"/> is the option's price
    /// on this product; only <see cref="OptionSelectionState.Added"/> options contribute it to the line total.
    /// </summary>
    private static CartDraftOption ToDraftOption(CatalogProductOptionDto link, OptionSelectionState state, decimal quantity)
    {
        var delta = link.PriceDeltaOverride ?? link.Option?.PriceDelta ?? 0m;
        return new CartDraftOption
        {
            OptionId = link.OptionId!.Value,
            OptionName = link.Option?.Name ?? string.Empty,
            Delta = delta,
            EffectiveDelta = state == OptionSelectionState.Added ? delta : 0m,
            Quantity = quantity,
            SelectionState = state
        };
    }

    /// <summary>Why this cart can't have an item, in words for the customer, or <see langword="null"/> if it can.</summary>
    private static string? UnavailableReason(string? name, CatalogStatusDto? status, Cart cart, bool? hiddenByGroup = false, bool? internalByGroup = false)
    {
        // Customers never see internal items, so this doesn't name them.
        if (status is null || !cart.AllowInternalItems && (status.InternalOnly is not null || internalByGroup == true))
            return "That item is not available.";
        if (status.Hidden is not null || hiddenByGroup == true)
            return $"{name} is not available.";
        return status.OutOfStock is not null ? $"{name} is out of stock." : null;
    }

    private static CartDraft DeserializeDraft(Cart cart)
    {
        if (string.IsNullOrWhiteSpace(cart.DraftOrder))
            return new CartDraft();

        try { return JsonSerializer.Deserialize<CartDraft>(cart.DraftOrder) ?? new CartDraft(); }
        catch { return new CartDraft(); }
    }

    private async Task<CartLookupResult> SaveDraftAsync(Cart cart, CartDraft draft)
    {
        cart.DraftOrder = JsonSerializer.Serialize(draft);
        cart.LastActive = DateTimeOffset.UtcNow;

        await using var db = await _contextFactory.CreateDbContextAsync();
        db.Carts.Update(cart);
        await db.SaveChangesAsync();

        _cache.UpdateCache(cart);

        return CartLookupResult.Found(cart);
    }
}
