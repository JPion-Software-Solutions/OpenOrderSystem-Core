using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Catalog.Interfaces;

namespace OpenOrderSystem.Core.Services.Catalog;

public class CatalogService : ICatalogManager
{
    private readonly IDbContextFactory<OosDbContext> _contextFactory;

    public CatalogService(IDbContextFactory<OosDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    // ===========================
    // IReadOnlyCatalog — Products
    // ===========================

    public async Task<CatalogProductQueryResult> FindProduct(Guid id, ProductLocatorFlags flags = ProductLocatorFlags.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var hiddenGroups = await HiddenProductGroupIdsAsync(ctx);
            var entity = await BuildProductQuery(ctx, flags, hiddenGroups).FirstOrDefaultAsync(p => p.Id == id);
            if (entity is null)
                return NotFoundProduct(flags);

            var options = await LoadOptionsIfRequested(ctx, id, flags);
            var snapshot = await LoadSnapshotIfRequested(ctx, entity.Id, flags);
            return OkProduct(ToProductDto(entity, options, flags, hiddenGroups, snapshot), flags);
        }
        catch (Exception ex) { return ErrorProduct(ex, flags); }
    }

    public async Task<CatalogProductQueryResult> FindProduct(string name, ProductLocatorFlags flags = ProductLocatorFlags.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var hiddenGroups = await HiddenProductGroupIdsAsync(ctx);
            var entity = await BuildProductQuery(ctx, flags, hiddenGroups).FirstOrDefaultAsync(p => p.Name == name);
            if (entity is null)
                return NotFoundProduct(flags);

            var options = await LoadOptionsIfRequested(ctx, entity.Id, flags);
            var snapshot = await LoadSnapshotIfRequested(ctx, entity.Id, flags);
            return OkProduct(ToProductDto(entity, options, flags, hiddenGroups, snapshot), flags);
        }
        catch (Exception ex) { return ErrorProduct(ex, flags); }
    }

    public async Task<CatalogProductQueryResult> FindProducts(Guid groupId, ProductLocatorFlags flags = ProductLocatorFlags.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var groupIds = await CollectGroupIds(ctx, groupId, CatalogGroupType.Product, flags);
            var hiddenGroups = await HiddenProductGroupIdsAsync(ctx);
            var entities = await BuildProductQuery(ctx, flags, hiddenGroups)
                .Where(p => p.GroupId.HasValue && groupIds.Contains(p.GroupId.Value))
                .ToListAsync();

            return OkProducts(await MapProducts(ctx, entities, flags, hiddenGroups), flags);
        }
        catch (Exception ex) { return ErrorProduct(ex, flags); }
    }

    public async Task<CatalogProductQueryResult> FindProducts(string groupName, ProductLocatorFlags flags = ProductLocatorFlags.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var matchingGroupIds = await ctx.ProductGroups
                .Where(g => g.Name == groupName)
                .Select(g => g.Id)
                .ToListAsync();

            if (matchingGroupIds.Count == 0)
                return OkProducts([], flags);

            var groupIds = new HashSet<Guid>();
            foreach (var gid in matchingGroupIds)
                groupIds.UnionWith(await CollectGroupIds(ctx, gid, CatalogGroupType.Product, flags));

            var hiddenGroups = await HiddenProductGroupIdsAsync(ctx);
            var entities = await BuildProductQuery(ctx, flags, hiddenGroups)
                .Where(p => p.GroupId.HasValue && groupIds.Contains(p.GroupId.Value))
                .ToListAsync();

            return OkProducts(await MapProducts(ctx, entities, flags, hiddenGroups), flags);
        }
        catch (Exception ex) { return ErrorProduct(ex, flags); }
    }

    public async Task<CatalogProductQueryResult> EnrichProduct(CatalogProductDto product, ProductLocatorFlags flags = ProductLocatorFlags.None)
    {
        if (product.Id is null)
            return new CatalogProductQueryResult { Status = CatalogResultStatus.ValidationError, Message = "Product.Id must be set.", WithFlags = flags };
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var hiddenGroups = await HiddenProductGroupIdsAsync(ctx);
            var entity = await BuildProductQuery(ctx, flags, hiddenGroups).FirstOrDefaultAsync(p => p.Id == product.Id.Value);
            if (entity is null)
                return NotFoundProduct(flags);

            var options = await LoadOptionsIfRequested(ctx, entity.Id, flags);
            var snapshot = await LoadSnapshotIfRequested(ctx, entity.Id, flags);
            return OkProduct(ToProductDto(entity, options, flags, hiddenGroups, snapshot), flags);
        }
        catch (Exception ex) { return ErrorProduct(ex, flags); }
    }

    // ===========================
    // IReadOnlyCatalog — Variants
    // ===========================

    public async Task<CatalogVariantQueryResult> FindVariant(Guid id, CatalogVisibility visibility = CatalogVisibility.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Variants.AsNoTracking().Include(v => v.Product).FirstOrDefaultAsync(v => v.Id == id);
            var hiddenGroups = await HiddenProductGroupIdsAsync(ctx);
            return entity is null
                   || !IsVisible(visibility, entity.Flags.HasFlag(VariantFlags.Hidden) || IsHidden(entity.Product!, hiddenGroups),
                       entity.ArchivedUtc ?? entity.Product!.ArchivedUtc)
                ? new CatalogVariantQueryResult { Status = CatalogResultStatus.NotFound }
                : new CatalogVariantQueryResult { Results = [ToVariantDto(entity)] };
        }
        catch (Exception ex) { return new CatalogVariantQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    // ===========================
    // IReadOnlyCatalog — Options
    // ===========================

    public async Task<CatalogOptionQueryResult> FindOption(Guid id, CatalogVisibility visibility = CatalogVisibility.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await OptionQuery(ctx, visibility).FirstOrDefaultAsync(o => o.Id == id);
            return entity is null
                ? new CatalogOptionQueryResult { Status = CatalogResultStatus.NotFound }
                : new CatalogOptionQueryResult { Results = [ToOptionDto(entity)] };
        }
        catch (Exception ex) { return new CatalogOptionQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogOptionQueryResult> FindOption(string name, CatalogVisibility visibility = CatalogVisibility.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await OptionQuery(ctx, visibility).FirstOrDefaultAsync(o => o.Name == name);
            return entity is null
                ? new CatalogOptionQueryResult { Status = CatalogResultStatus.NotFound }
                : new CatalogOptionQueryResult { Results = [ToOptionDto(entity)] };
        }
        catch (Exception ex) { return new CatalogOptionQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogOptionQueryResult> FindOptions(Guid groupId, CatalogVisibility visibility = CatalogVisibility.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entities = await OptionQuery(ctx, visibility).Where(o => o.GroupId == groupId).ToListAsync();
            return new CatalogOptionQueryResult { Results = entities.Select(ToOptionDto).ToList() };
        }
        catch (Exception ex) { return new CatalogOptionQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogOptionQueryResult> FindOptions(string groupName, CatalogVisibility visibility = CatalogVisibility.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var groupIds = await ctx.OptionGroups.Where(g => g.Name == groupName).Select(g => g.Id).ToListAsync();
            if (groupIds.Count == 0)
                return new CatalogOptionQueryResult();

            var entities = await OptionQuery(ctx, visibility)
                .Where(o => o.GroupId.HasValue && groupIds.Contains(o.GroupId.Value))
                .ToListAsync();
            return new CatalogOptionQueryResult { Results = entities.Select(ToOptionDto).ToList() };
        }
        catch (Exception ex) { return new CatalogOptionQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    // =========================
    // IReadOnlyCatalog — Media
    // =========================

    public async Task<CatalogMediaQueryResult> FindMedia(Guid id)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Media.FirstOrDefaultAsync(m => m.Id == id);
            return entity is null
                ? new CatalogMediaQueryResult { Status = CatalogResultStatus.NotFound }
                : new CatalogMediaQueryResult { Results = [ToMediaDto(entity)] };
        }
        catch (Exception ex) { return new CatalogMediaQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogMediaQueryResult> FindMedia(string name)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Media.FirstOrDefaultAsync(m => m.Name == name);
            return entity is null
                ? new CatalogMediaQueryResult { Status = CatalogResultStatus.NotFound }
                : new CatalogMediaQueryResult { Results = [ToMediaDto(entity)] };
        }
        catch (Exception ex) { return new CatalogMediaQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogMediaQueryResult> FindMediaInGroup(Guid groupId)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entities = await ctx.Media.Where(m => m.GroupId == groupId).ToListAsync();
            return new CatalogMediaQueryResult { Results = entities.Select(ToMediaDto).ToList() };
        }
        catch (Exception ex) { return new CatalogMediaQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogMediaQueryResult> FindMediaInGroup(string groupName)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var groupIds = await ctx.MediaGroups.Where(g => g.Name == groupName).Select(g => g.Id).ToListAsync();
            if (groupIds.Count == 0)
                return new CatalogMediaQueryResult();

            var entities = await ctx.Media
                .Where(m => m.GroupId.HasValue && groupIds.Contains(m.GroupId.Value))
                .ToListAsync();
            return new CatalogMediaQueryResult { Results = entities.Select(ToMediaDto).ToList() };
        }
        catch (Exception ex) { return new CatalogMediaQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    // ==========================
    // IReadOnlyCatalog — Groups
    // ==========================

    public Task<CatalogGroupQueryResult> FindGroup(Guid id, CatalogGroupType groupType, CatalogVisibility visibility = CatalogVisibility.None) =>
        QueryGroups(groupType, visibility, g => g.Id == id, single: true);

    public Task<CatalogGroupQueryResult> FindGroups(string name, CatalogGroupType groupType, CatalogVisibility visibility = CatalogVisibility.None) =>
        QueryGroups(groupType, visibility, g => g.Name == name);

    public Task<CatalogGroupQueryResult> ListGroups(CatalogGroupType groupType, CatalogVisibility visibility = CatalogVisibility.None) =>
        QueryGroups(groupType, visibility, _ => true);

    /// <summary>
    /// Loads every group of a type and filters in memory: a group's visibility depends on its ancestors, and there
    /// are only ever a handful.
    /// </summary>
    private async Task<CatalogGroupQueryResult> QueryGroups(CatalogGroupType groupType, CatalogVisibility visibility,
        Func<CatalogGroupDto, bool> match, bool single = false)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var hiddenGroups = groupType == CatalogGroupType.Product ? await HiddenProductGroupIdsAsync(ctx) : [];
            var results = (await LoadGroupsAsync(ctx, groupType))
                .Where(g => match(g) && IsVisible(visibility, hiddenGroups.Contains(g.Id!.Value), g.ArchivedUtc))
                .OrderBy(g => g.SortPriority).ThenBy(g => g.Name)
                .ToList();
            return single && results.Count == 0
                ? new CatalogGroupQueryResult { Status = CatalogResultStatus.NotFound, GroupType = groupType }
                : new CatalogGroupQueryResult { Results = results, GroupType = groupType };
        }
        catch (Exception ex) { return new CatalogGroupQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message, GroupType = groupType }; }
    }

    // ==========================
    // ICatalogManager — Products
    // ==========================

    public async Task<CatalogProductQueryResult> AddProduct(CatalogProductDto product)
    {
        if (string.IsNullOrWhiteSpace(product.Name))
            return new CatalogProductQueryResult { Status = CatalogResultStatus.ValidationError, Message = "Product name is required." };
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = new Product
            {
                Name        = product.Name,
                Description = product.Description,
                Keywords    = product.Keywords,
                Flags       = product.Flags ?? ProductFlags.None,
            };
            ApplyMetadata(product.Metadata, entity.SetMetadata, entity.RemoveMetadata);

            if (await ApplyProductLinksAsync(ctx, entity, product) is { } linkError)
                return new CatalogProductQueryResult { Status = linkError.Status, Message = linkError.Message };
            var (error, options) = await ValidateChildrenAsync(ctx, entity.Id, new HashSet<Guid>(), product);
            if (error is not null)
                return new CatalogProductQueryResult { Status = error.Status, Message = error.Message };

            ctx.Products.Add(entity);
            if (product.Variants is not null)
                ApplyVariants(ctx, entity, product.Variants);
            var links = product.Options is null ? [] : ApplyOptionLinks(ctx, entity.Id, [], product.Options, options);

            var linkDtos = links.Where(po => po.Option?.ArchivedUtc is null).Select(ToProductOptionDto).ToList();
            await StageSnapshotAsync(ctx, entity, linkDtos);
            await ctx.SaveChangesAsync();
            return OkProduct(ToProductDto(entity, linkDtos, EditedProductFlags, await HiddenProductGroupIdsAsync(ctx)), EditedProductFlags);
        }
        catch (Exception ex) { return ErrorProduct(ex); }
    }

    public async Task<CatalogProductQueryResult> UpdateProduct(CatalogProductDto product, CatalogClearFields clear = CatalogClearFields.None)
    {
        if (product.Id is null)
            return new CatalogProductQueryResult { Status = CatalogResultStatus.ValidationError, Message = "Product.Id is required for update." };
        if (ValidateClear(clear,
                (CatalogClearFields.Description, product.Description is not null),
                (CatalogClearFields.Keywords, product.Keywords is not null),
                (CatalogClearFields.CoverMedia, product.CoverMedia?.Id is not null),
                (CatalogClearFields.MediaAlbum, product.MediaAlbum?.Id is not null),
                (CatalogClearFields.Group, product.CatalogProductGroup?.Id is not null)) is { } clearError)
            return new CatalogProductQueryResult { Status = clearError.Status, Message = clearError.Message };
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            // Archived products remain editable so they can be corrected before being restored.
            var entity = await BuildProductQuery(ctx, ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeMedia | ProductLocatorFlags.IncludeArchived | ProductLocatorFlags.IncludeHidden)
                .FirstOrDefaultAsync(p => p.Id == product.Id.Value);
            if (entity is null)
                return NotFoundProduct();

            var (error, options) = await ValidateChildrenAsync(ctx, entity.Id, entity.Variants.Select(v => v.Id).ToHashSet(), product);
            if (error is not null)
                return new CatalogProductQueryResult { Status = error.Status, Message = error.Message };

            // Nothing is saved when this fails: the context is dropped.
            if (await ApplyProductLinksAsync(ctx, entity, product) is { } linkError)
                return new CatalogProductQueryResult { Status = linkError.Status, Message = linkError.Message };

            if (product.Name        is not null) entity.Name        = product.Name;
            if (product.Description is not null) entity.Description = product.Description;
            if (product.Keywords    is not null) entity.Keywords    = product.Keywords;
            if (clear.HasFlag(CatalogClearFields.Description)) entity.Description = null;
            if (clear.HasFlag(CatalogClearFields.Keywords))    entity.Keywords    = null;
            if (clear.HasFlag(CatalogClearFields.CoverMedia))  (entity.CoverMediaId, entity.CoverMedia) = (null, null);
            if (clear.HasFlag(CatalogClearFields.MediaAlbum))  (entity.AlbumId, entity.Album) = (null, null);
            if (clear.HasFlag(CatalogClearFields.Group))       (entity.GroupId, entity.Group) = (null, null);
            ApplyMetadata(product.Metadata, entity.SetMetadata, entity.RemoveMetadata);

            if (product.Variants is not null)
                ApplyVariants(ctx, entity, product.Variants);

            var existingLinks = await ctx.ProductOptions
                .Include(po => po.Option)
                .Where(po => po.ProductId == entity.Id)
                .ToListAsync();
            var links = product.Options is null
                ? existingLinks
                : ApplyOptionLinks(ctx, entity.Id, existingLinks, product.Options, options);

            var linkDtos = links.Where(po => po.Option?.ArchivedUtc is null).Select(ToProductOptionDto).ToList();
            await StageSnapshotAsync(ctx, entity, linkDtos);
            await ctx.SaveChangesAsync();
            return OkProduct(ToProductDto(entity, linkDtos, EditedProductFlags, await HiddenProductGroupIdsAsync(ctx)), EditedProductFlags);
        }
        catch (Exception ex) { return ErrorProduct(ex); }
    }

    public async Task<CatalogProductQueryResult> ArchiveProduct(CatalogProductDto product)
    {
        if (product.Id is null)
            return new CatalogProductQueryResult { Status = CatalogResultStatus.ValidationError, Message = "Product.Id is required for archive." };
        return await ArchiveProduct(product.Id.Value);
    }

    public Task<CatalogProductQueryResult> ArchiveProduct(Guid productId) => SetArchived(productId, true);

    public async Task<CatalogProductQueryResult> RestoreProduct(CatalogProductDto product)
    {
        if (product.Id is null)
            return new CatalogProductQueryResult { Status = CatalogResultStatus.ValidationError, Message = "Product.Id is required for restore." };
        return await RestoreProduct(product.Id.Value);
    }

    public Task<CatalogProductQueryResult> RestoreProduct(Guid productId) => SetArchived(productId, false);

    public async Task<CatalogProductQueryResult> UpdateProductFlags(Guid productId, ProductFlags set = ProductFlags.None, ProductFlags clear = ProductFlags.None)
    {
        if ((set & clear) != ProductFlags.None)
            return new CatalogProductQueryResult { Status = CatalogResultStatus.ValidationError, Message = $"Flags cannot be both set and cleared: {set & clear}." };
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Products.Include(p => p.Group).FirstOrDefaultAsync(p => p.Id == productId);
            if (entity is null)
                return NotFoundProduct();

            var flags = (entity.Flags | set) & ~clear;
            if (flags != entity.Flags)
            {
                entity.Flags = flags;
                await ctx.SaveChangesAsync();
            }
            return OkProduct(ToProductDto(entity, null, ProductLocatorFlags.None, await HiddenProductGroupIdsAsync(ctx)), ProductLocatorFlags.IncludeArchived | ProductLocatorFlags.IncludeHidden);
        }
        catch (Exception ex) { return ErrorProduct(ex); }
    }

    private async Task<CatalogProductQueryResult> SetArchived(Guid productId, bool archived)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Products.Include(p => p.Group).FirstOrDefaultAsync(p => p.Id == productId);
            if (entity is null)
                return NotFoundProduct();

            if (!archived && entity.ArchivedUtc.HasValue && entity.Group?.ArchivedUtc is not null)
                return new CatalogProductQueryResult { Status = CatalogResultStatus.Conflict, Message = $"Its category '{entity.Group.Name}' is archived. Restore the category first." };

            if (entity.ArchivedUtc.HasValue != archived)
            {
                entity.ArchivedUtc = archived ? DateTimeOffset.UtcNow : null;
                await ctx.SaveChangesAsync();
            }
            return OkProduct(ToProductDto(entity, null, ProductLocatorFlags.None, await HiddenProductGroupIdsAsync(ctx)), ProductLocatorFlags.IncludeArchived | ProductLocatorFlags.IncludeHidden);
        }
        catch (Exception ex) { return ErrorProduct(ex); }
    }

    // ==========================
    // ICatalogManager — Variants
    // ==========================

    public Task<CatalogVariantQueryResult> ArchiveVariant(Guid variantId) => SetVariantArchived(variantId, true);

    public Task<CatalogVariantQueryResult> RestoreVariant(Guid variantId) => SetVariantArchived(variantId, false);

    private async Task<CatalogVariantQueryResult> SetVariantArchived(Guid variantId, bool archived)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Variants.FirstOrDefaultAsync(v => v.Id == variantId);
            if (entity is null)
                return new CatalogVariantQueryResult { Status = CatalogResultStatus.NotFound };

            if (entity.ArchivedUtc.HasValue != archived)
            {
                entity.ArchivedUtc = archived ? DateTimeOffset.UtcNow : null;
                await SnapshotAffectedProductsAsync(ctx, [entity.ProductId]);
                await ctx.SaveChangesAsync();
            }
            return new CatalogVariantQueryResult { Results = [ToVariantDto(entity)] };
        }
        catch (Exception ex) { return new CatalogVariantQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogVariantQueryResult> UpdateVariantFlags(Guid variantId, VariantFlags set = VariantFlags.None, VariantFlags clear = VariantFlags.None)
    {
        if ((set & clear) != VariantFlags.None)
            return new CatalogVariantQueryResult { Status = CatalogResultStatus.ValidationError, Message = $"Flags cannot be both set and cleared: {set & clear}." };
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Variants.FirstOrDefaultAsync(v => v.Id == variantId);
            if (entity is null)
                return new CatalogVariantQueryResult { Status = CatalogResultStatus.NotFound };

            entity.Flags = (entity.Flags | set) & ~clear;
            await ctx.SaveChangesAsync();
            return new CatalogVariantQueryResult { Results = [ToVariantDto(entity)] };
        }
        catch (Exception ex) { return new CatalogVariantQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    // ==========================
    // ICatalogManager — Options
    // ==========================

    public async Task<CatalogOptionQueryResult> AddOption(CatalogOptionDto option)
    {
        if (string.IsNullOrWhiteSpace(option.Name))
            return new CatalogOptionQueryResult { Status = CatalogResultStatus.ValidationError, Message = "Option name is required." };
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = new Option
            {
                Name       = option.Name,
                PriceDelta = option.PriceDelta ?? 0m,
                Flags      = option.Flags      ?? OptionFlags.None,
                GroupId    = option.GroupId,
            };
            ApplyMetadata(option.Metadata, entity.SetMetadata, entity.RemoveMetadata);
            ctx.Options.Add(entity);
            await ctx.SaveChangesAsync();
            return new CatalogOptionQueryResult { Results = [ToOptionDto(entity)] };
        }
        catch (Exception ex) { return new CatalogOptionQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogResult> UpdateOption(CatalogOptionDto option, CatalogClearFields clear = CatalogClearFields.None)
    {
        if (option.Id is null)
            return Fail(CatalogResultStatus.ValidationError, "Option.Id is required for update.");
        if (ValidateClear(clear, (CatalogClearFields.Group, option.GroupId.HasValue)) is { } clearError)
            return clearError;
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Options.FirstOrDefaultAsync(o => o.Id == option.Id.Value);
            if (entity is null) return NotFound();

            if (option.Name       is not null) entity.Name       = option.Name;
            if (option.PriceDelta.HasValue)    entity.PriceDelta = option.PriceDelta.Value;
            if (option.Flags.HasValue)         entity.Flags      = option.Flags.Value;
            if (option.GroupId.HasValue)       entity.GroupId    = option.GroupId;
            if (clear.HasFlag(CatalogClearFields.Group)) entity.GroupId = null;
            ApplyMetadata(option.Metadata, entity.SetMetadata, entity.RemoveMetadata);

            await ctx.SaveChangesAsync();
            return Ok();
        }
        catch (Exception ex) { return StorageError(ex); }
    }

    public Task<CatalogOptionQueryResult> ArchiveOption(Guid optionId) => SetOptionArchived(optionId, true);

    public Task<CatalogOptionQueryResult> RestoreOption(Guid optionId) => SetOptionArchived(optionId, false);

    private async Task<CatalogOptionQueryResult> SetOptionArchived(Guid optionId, bool archived)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Options.FirstOrDefaultAsync(o => o.Id == optionId);
            if (entity is null)
                return new CatalogOptionQueryResult { Status = CatalogResultStatus.NotFound };

            if (entity.ArchivedUtc.HasValue != archived)
            {
                entity.ArchivedUtc = archived ? DateTimeOffset.UtcNow : null;
                await ctx.SaveChangesAsync();
            }
            return new CatalogOptionQueryResult { Results = [ToOptionDto(entity)] };
        }
        catch (Exception ex) { return new CatalogOptionQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    // ========================
    // ICatalogManager — Media
    // ========================

    public async Task<CatalogMediaQueryResult> AddMedia(CatalogMediaDto media)
    {
        if (string.IsNullOrWhiteSpace(media.Name))
            return new CatalogMediaQueryResult { Status = CatalogResultStatus.ValidationError, Message = "Media name is required." };
        if (string.IsNullOrWhiteSpace(media.Filepath))
            return new CatalogMediaQueryResult { Status = CatalogResultStatus.ValidationError, Message = "Media filepath is required." };
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = new Media
            {
                Name             = media.Name,
                Description      = media.Description,
                Filepath         = media.Filepath,
                OriginalFileName = media.OriginalFileName,
                Extension        = media.Extension        ?? string.Empty,
                MimeType         = media.MimeType         ?? string.Empty,
                MediaType        = media.MediaType        ?? Data.DataModels.V2.Catalog.MediaType.Unsupported,
                SizeBytes        = media.SizeBytes        ?? 0,
                Hash             = media.Hash             ?? string.Empty,
                GroupId          = media.GroupId,
            };
            ApplyMetadata(media.Metadata, entity.SetMetadata, entity.RemoveMetadata);

            ctx.Media.Add(entity);
            await ctx.SaveChangesAsync();
            return new CatalogMediaQueryResult { Results = [ToMediaDto(entity)] };
        }
        catch (Exception ex) { return new CatalogMediaQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogResult> UpdateMedia(CatalogMediaDto media, CatalogClearFields clear = CatalogClearFields.None)
    {
        if (media.Id is null)
            return Fail(CatalogResultStatus.ValidationError, "Media.Id is required for update.");
        if (ValidateClear(clear,
                (CatalogClearFields.Description, media.Description is not null),
                (CatalogClearFields.OriginalFileName, media.OriginalFileName is not null),
                (CatalogClearFields.Group, media.GroupId.HasValue)) is { } clearError)
            return clearError;
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Media.FirstOrDefaultAsync(m => m.Id == media.Id.Value);
            if (entity is null) return NotFound();

            if (media.Name             is not null) entity.Name             = media.Name;
            if (media.Description      is not null) entity.Description      = media.Description;
            if (media.Filepath         is not null) entity.Filepath         = media.Filepath;
            if (media.OriginalFileName is not null) entity.OriginalFileName = media.OriginalFileName;
            if (media.Extension        is not null) entity.Extension        = media.Extension;
            if (media.MimeType         is not null) entity.MimeType         = media.MimeType;
            if (media.MediaType.HasValue)            entity.MediaType        = media.MediaType.Value;
            if (media.SizeBytes.HasValue)            entity.SizeBytes        = media.SizeBytes.Value;
            if (media.Hash             is not null) entity.Hash             = media.Hash;
            if (media.GroupId.HasValue)              entity.GroupId          = media.GroupId;
            if (clear.HasFlag(CatalogClearFields.Description))      entity.Description      = null;
            if (clear.HasFlag(CatalogClearFields.OriginalFileName)) entity.OriginalFileName = null;
            if (clear.HasFlag(CatalogClearFields.Group))            entity.GroupId          = null;
            entity.UpdatedUtc = DateTimeOffset.UtcNow;

            ApplyMetadata(media.Metadata, entity.SetMetadata, entity.RemoveMetadata);

            await ctx.SaveChangesAsync();
            return Ok();
        }
        catch (Exception ex) { return StorageError(ex); }
    }

    public async Task<CatalogResult> DeleteMedia(CatalogMediaDto media)
    {
        if (media.Id is null)
            return Fail(CatalogResultStatus.ValidationError, "Media.Id is required for delete.");
        return await DeleteMedia(media.Id.Value);
    }

    public async Task<CatalogResult> DeleteMedia(Guid mediaId)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Media.FirstOrDefaultAsync(m => m.Id == mediaId);
            if (entity is null) return NotFound();

            ctx.Media.Remove(entity);
            await ctx.SaveChangesAsync();
            return Ok();
        }
        catch (Exception ex) { return StorageError(ex); }
    }

    // ========================
    // ICatalogManager — Groups
    // ========================

    public async Task<CatalogGroupQueryResult> AddGroup(CatalogGroupDto group, CatalogGroupType groupType)
    {
        if (string.IsNullOrWhiteSpace(group.Name))
            return FailGroup(CatalogResultStatus.ValidationError, "Group name is required.", groupType);
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            if (group.ParentId is { } parentId && await ValidateParentAsync(ctx, null, parentId, groupType) is { } parentError)
                return FailGroup(parentError.Status, parentError.Message, groupType);

            CatalogGroupDto dto;
            switch (groupType)
            {
                case CatalogGroupType.Product:
                    var productGroup = NewGroup<ProductGroup, Product>(group);
                    productGroup.Flags = group.Flags ?? ProductGroupFlags.None;
                    ctx.ProductGroups.Add(productGroup);
                    dto = ToGroupDto(productGroup);
                    break;
                case CatalogGroupType.Option:
                    var optionGroup = NewGroup<OptionGroup, Option>(group);
                    ctx.OptionGroups.Add(optionGroup);
                    dto = ToGroupDto(optionGroup);
                    break;
                case CatalogGroupType.Media:
                    var mediaGroup = NewGroup<MediaGroup, Media>(group);
                    ctx.MediaGroups.Add(mediaGroup);
                    dto = ToGroupDto(mediaGroup);
                    break;
                case CatalogGroupType.Variant:
                    var variantGroup = NewGroup<VariantGroup, Variant>(group);
                    ctx.VariantGroups.Add(variantGroup);
                    dto = ToGroupDto(variantGroup);
                    break;
                default:
                    return FailGroup(CatalogResultStatus.ValidationError, $"Unknown group type '{groupType}'.", groupType);
            }
            await ctx.SaveChangesAsync();
            return new CatalogGroupQueryResult { Results = [dto], GroupType = groupType };
        }
        catch (Exception ex) { return FailGroup(CatalogResultStatus.StorageError, ex.Message, groupType); }
    }

    public async Task<CatalogResult> UpdateGroup(CatalogGroupDto group, CatalogGroupType groupType, CatalogClearFields clear = CatalogClearFields.None)
    {
        if (group.Id is null)
            return Fail(CatalogResultStatus.ValidationError, "Group.Id is required for update.");
        if (ValidateClear(clear, (CatalogClearFields.Parent, group.ParentId.HasValue)) is { } clearError)
            return clearError;
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            CatalogResult result = groupType switch
            {
                CatalogGroupType.Product => await PatchGroup<ProductGroup, Product>(ctx, groupType, group, clear),
                CatalogGroupType.Option  => await PatchGroup<OptionGroup, Option>(ctx, groupType, group, clear),
                CatalogGroupType.Media   => await PatchGroup<MediaGroup, Media>(ctx, groupType, group, clear),
                CatalogGroupType.Variant => await PatchGroup<VariantGroup, Variant>(ctx, groupType, group, clear),
                _                        => NotFound()
            };
            if (!result.IsSuccess) return result;
            await ctx.SaveChangesAsync();
            return Ok();
        }
        catch (Exception ex) { return StorageError(ex); }
    }

    public async Task<CatalogGroupQueryResult> UpdateProductGroupFlags(Guid groupId, ProductGroupFlags set = ProductGroupFlags.None, ProductGroupFlags clear = ProductGroupFlags.None)
    {
        const CatalogGroupType type = CatalogGroupType.Product;
        if ((set & clear) != ProductGroupFlags.None)
            return FailGroup(CatalogResultStatus.ValidationError, $"Flags cannot be both set and cleared: {set & clear}.", type);
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.ProductGroups.FirstOrDefaultAsync(g => g.Id == groupId);
            if (entity is null)
                return FailGroup(CatalogResultStatus.NotFound, null, type);

            entity.Flags = (entity.Flags | set) & ~clear;
            await ctx.SaveChangesAsync();
            return new CatalogGroupQueryResult { Results = [ToGroupDto(entity)], GroupType = type };
        }
        catch (Exception ex) { return FailGroup(CatalogResultStatus.StorageError, ex.Message, type); }
    }

    public async Task<CatalogGroupQueryResult> ArchiveProductGroup(Guid groupId)
    {
        const CatalogGroupType type = CatalogGroupType.Product;
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.ProductGroups.FirstOrDefaultAsync(g => g.Id == groupId);
            if (entity is null)
                return FailGroup(CatalogResultStatus.NotFound, null, type);

            if (entity.ArchivedUtc is null)
            {
                if (await ctx.Products.AnyAsync(p => p.GroupId == groupId && p.ArchivedUtc == null)
                    || await ctx.ProductGroups.AnyAsync(g => g.ParentId == groupId && g.ArchivedUtc == null))
                    return FailGroup(CatalogResultStatus.Conflict, $"'{entity.Name}' still has products or categories in it. Move or archive them first.", type);

                entity.ArchivedUtc = DateTimeOffset.UtcNow;
                await ctx.SaveChangesAsync();
            }
            return new CatalogGroupQueryResult { Results = [ToGroupDto(entity)], GroupType = type };
        }
        catch (Exception ex) { return FailGroup(CatalogResultStatus.StorageError, ex.Message, type); }
    }

    public async Task<CatalogGroupQueryResult> RestoreProductGroup(Guid groupId)
    {
        const CatalogGroupType type = CatalogGroupType.Product;
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.ProductGroups.Include(g => g.Parent).FirstOrDefaultAsync(g => g.Id == groupId);
            if (entity is null)
                return FailGroup(CatalogResultStatus.NotFound, null, type);

            if (entity.ArchivedUtc is not null)
            {
                if (entity.Parent?.ArchivedUtc is not null)
                    return FailGroup(CatalogResultStatus.Conflict, $"Its parent category '{entity.Parent.Name}' is archived. Restore that first.", type);

                entity.ArchivedUtc = null;
                await ctx.SaveChangesAsync();
            }
            return new CatalogGroupQueryResult { Results = [ToGroupDto(entity)], GroupType = type };
        }
        catch (Exception ex) { return FailGroup(CatalogResultStatus.StorageError, ex.Message, type); }
    }

    public async Task<CatalogResult> DeleteGroup(CatalogGroupDto group, CatalogGroupType groupType)
    {
        if (group.Id is null)
            return Fail(CatalogResultStatus.ValidationError, "Group.Id is required for delete.");
        return await DeleteGroup(group.Id.Value, groupType);
    }

    public async Task<CatalogResult> DeleteGroup(Guid groupId, CatalogGroupType groupType)
    {
        if (groupType == CatalogGroupType.Product)
            return Fail(CatalogResultStatus.ValidationError, "Product groups are archived, not deleted. Use ArchiveProductGroup.");
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            CatalogResult result = groupType switch
            {
                CatalogGroupType.Option  => await RemoveGroup(ctx.OptionGroups, ctx, groupId),
                CatalogGroupType.Media   => await RemoveGroup(ctx.MediaGroups, ctx, groupId),
                CatalogGroupType.Variant => await RemoveGroup(ctx.VariantGroups, ctx, groupId),
                _                        => NotFound()
            };
            return result;
        }
        catch (Exception ex) { return StorageError(ex); }
    }

    // ======================================
    // ICatalogManager — Variant pricing (bulk)
    // ======================================

    public async Task<CatalogResult> UpdateVariantGroupPricing(Guid variantGroupId, decimal? price, decimal? strikePrice)
    {
        if (price is null && strikePrice is null) return Ok();
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var variants = await ctx.Variants.Where(v => v.GroupId == variantGroupId).ToListAsync();
            ApplyPricing(variants, price, strikePrice);
            await SnapshotAffectedProductsAsync(ctx, variants.Select(v => v.ProductId).Distinct());
            await ctx.SaveChangesAsync();
            return Ok();
        }
        catch (Exception ex) { return StorageError(ex); }
    }

    public async Task<CatalogResult> UpdateVariantGroupPricing(string variantGroupName, decimal? price, decimal? strikePrice)
    {
        if (price is null && strikePrice is null) return Ok();
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var groupIds = await ctx.VariantGroups
                .Where(g => g.Name == variantGroupName)
                .Select(g => g.Id)
                .ToListAsync();
            if (groupIds.Count == 0)
                return NotFound();

            var variants = await ctx.Variants
                .Where(v => v.GroupId.HasValue && groupIds.Contains(v.GroupId.Value))
                .ToListAsync();
            ApplyPricing(variants, price, strikePrice);
            await SnapshotAffectedProductsAsync(ctx, variants.Select(v => v.ProductId).Distinct());
            await ctx.SaveChangesAsync();
            return Ok();
        }
        catch (Exception ex) { return StorageError(ex); }
    }

    // ========================
    // Product child helpers
    // ========================

    /// <summary>
    /// Validates the variant and option-link sets on <paramref name="dto"/> before anything is mutated.
    /// Returns the referenced options (tracked) so new links can be wired without a second lookup.
    /// </summary>
    private static async Task<(CatalogResult? Error, Dictionary<Guid, Option> Options)> ValidateChildrenAsync(
        OosDbContext ctx, Guid productId, IReadOnlySet<Guid> existingVariantIds, CatalogProductDto dto)
    {
        var options = new Dictionary<Guid, Option>();

        // Includes existingVariantIds that are archived: they can be edited, and stay archived.
        if (dto.Variants is not null)
        {
            foreach (var v in dto.Variants)
            {
                if (string.IsNullOrWhiteSpace(v.Name))
                    return (Fail(CatalogResultStatus.ValidationError, "Variant name is required."), options);
                if (v.Price is null or < 0m)
                    return (Fail(CatalogResultStatus.ValidationError, $"Variant '{v.Name}' requires a price of 0 or more."), options);
                if (v.ProductId.HasValue && v.ProductId != productId)
                    return (Fail(CatalogResultStatus.ValidationError, $"Variant '{v.Name}' cannot be moved to another product."), options);
                if (v.Id.HasValue && !existingVariantIds.Contains(v.Id.Value))
                    return (Fail(CatalogResultStatus.ValidationError, $"Variant '{v.Id}' does not belong to this product."), options);
            }

            var ids = dto.Variants.Where(v => v.Id.HasValue).Select(v => v.Id!.Value).ToList();
            if (ids.Count != ids.Distinct().Count())
                return (Fail(CatalogResultStatus.ValidationError, "Duplicate variant Id in request."), options);

            var groupIds = dto.Variants.Where(v => v.GroupId.HasValue).Select(v => v.GroupId!.Value).Distinct().ToList();
            if (groupIds.Count > 0 && await ctx.VariantGroups.CountAsync(g => groupIds.Contains(g.Id)) != groupIds.Count)
                return (Fail(CatalogResultStatus.ValidationError, "One or more variant groups do not exist."), options);

            var skus = dto.Variants.Where(v => v.Sku is not null).Select(v => v.Sku!).ToList();
            if (skus.Count != skus.Distinct().Count())
                return (Fail(CatalogResultStatus.Conflict, "Duplicate SKU in request."), options);
            if (skus.Count > 0)
            {
                // An archived variant keeps its SKU, and so does one this update is about to archive by leaving it out.
                var taken = await ctx.Variants
                    .Where(x => x.Sku != null && skus.Contains(x.Sku) && !ids.Contains(x.Id))
                    .Select(x => new { x.Sku, Archived = x.ProductId == productId || x.ArchivedUtc != null || x.Product!.ArchivedUtc != null })
                    .FirstOrDefaultAsync();
                if (taken is not null)
                    return (Fail(CatalogResultStatus.Conflict, taken.Archived
                        ? $"SKU '{taken.Sku}' is used by an archived item. Restore that item, or use a different SKU."
                        : $"SKU '{taken.Sku}' is already used by another product."), options);
            }
        }

        if (dto.Options is not null)
        {
            if (dto.Options.Any(o => o.OptionId is null))
                return (Fail(CatalogResultStatus.ValidationError, "Option link requires an OptionId."), options);
            if (dto.Options.Any(o => o.ProductId.HasValue && o.ProductId != productId))
                return (Fail(CatalogResultStatus.ValidationError, "Option link ProductId does not match the product."), options);

            var optionIds = dto.Options.Select(o => o.OptionId!.Value).ToList();
            if (optionIds.Count != optionIds.Distinct().Count())
                return (Fail(CatalogResultStatus.ValidationError, "Duplicate OptionId in request."), options);

            options = await ctx.Options.Where(o => optionIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id);
            if (options.Count != optionIds.Count)
                return (Fail(CatalogResultStatus.ValidationError, "One or more options do not exist."), options);

            var archivedIds = options.Values.Where(o => o.ArchivedUtc is not null).Select(o => o.Id).ToList();
            if (archivedIds.Count > 0
                && await ctx.ProductOptions.CountAsync(po => po.ProductId == productId && archivedIds.Contains(po.OptionId)) != archivedIds.Count)
                return (Fail(CatalogResultStatus.ValidationError, "An archived option can't be added to a product."), options);
        }

        return (null, options);
    }

    /// <summary>
    /// Syncs <paramref name="entity"/>'s variants to <paramref name="dtos"/> (full set, full state per entry).
    /// Must be called after validation.
    /// </summary>
    private static void ApplyVariants(OosDbContext ctx, Product entity, ICollection<CatalogVariantDto> dtos)
    {
        var keep = dtos.Where(d => d.Id.HasValue).Select(d => d.Id!.Value).ToHashSet();
        foreach (var removed in entity.Variants.Where(v => !keep.Contains(v.Id)))
            removed.ArchivedUtc ??= DateTimeOffset.UtcNow;

        var byId = entity.Variants.ToDictionary(v => v.Id);
        foreach (var dto in dtos)
        {
            Variant target;
            if (dto.Id.HasValue)
            {
                target = byId[dto.Id.Value];
            }
            else
            {
                // Explicit Add: a client-generated Guid key would otherwise be discovered as Unchanged.
                target = new Variant { ProductId = entity.Id, Flags = dto.Flags ?? VariantFlags.None };
                ctx.Variants.Add(target);
                // EF already did this if the product is tracked, and a second one would end up in the snapshot.
                if (!entity.Variants.Contains(target))
                    entity.Variants.Add(target);
            }

            target.Name         = dto.Name!;
            target.Price        = dto.Price!.Value;
            target.StrikePrice  = dto.StrikePrice;
            target.Cost         = dto.Cost;
            target.Sku          = dto.Sku;
            target.Barcode      = dto.Barcode;
            target.GroupId      = dto.GroupId;
            target.MetadataJson = null;
            ApplyMetadata(dto.Metadata, target.SetMetadata, target.RemoveMetadata);
        }
    }

    /// <summary>
    /// Syncs the product's option links to <paramref name="dtos"/> (full set, full state per entry) and
    /// returns the resulting link set. Must be called after validation.
    /// </summary>
    private static List<ProductOption> ApplyOptionLinks(OosDbContext ctx, Guid productId, List<ProductOption> existing,
        ICollection<CatalogProductOptionDto> dtos, Dictionary<Guid, Option> options)
    {
        var keep = dtos.Select(d => d.OptionId!.Value).ToHashSet();
        // Links to archived options are kept: normal reads leave them out, so the caller may not know about them.
        ctx.ProductOptions.RemoveRange(existing.Where(po => !keep.Contains(po.OptionId) && po.Option?.ArchivedUtc is null));

        var byOption = existing.Where(po => keep.Contains(po.OptionId)).ToDictionary(po => po.OptionId);
        var result = new List<ProductOption>(dtos.Count);
        foreach (var dto in dtos)
        {
            var optionId = dto.OptionId!.Value;
            if (!byOption.TryGetValue(optionId, out var link))
            {
                link = new ProductOption { ProductId = productId, OptionId = optionId, Option = options[optionId] };
                ctx.ProductOptions.Add(link);
            }

            link.DefaultState       = dto.DefaultState ?? ProductOptionDefaultState.Optional;
            link.PriceDeltaOverride = dto.PriceDeltaOverride;
            result.Add(link);
        }
        return result;
    }

    // ========================
    // Snapshot helpers
    // ========================

    private async Task StageSnapshotAsync(OosDbContext ctx, Product entity, ICollection<CatalogProductOptionDto>? options)
    {
        var flags = ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeMedia | ProductLocatorFlags.IncludeMetadata | ProductLocatorFlags.IncludeHidden;
        // Archive state, flags and the category are operational state, not product content, so they never produce a
        // new snapshot. Hidden variants are included, archived ones aren't.
        var dto = ToProductDto(entity, options, flags, new HashSet<Guid>());
        dto = dto with
        {
            IsArchived = null, ArchivedUtc = null, Flags = null, FlagStates = null, HiddenByGroup = null, CatalogProductGroup = null,
            Variants = dto.Variants?.Select(v => v with { Flags = null }).ToList()
        };
        var json = JsonSerializer.Serialize(dto);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

        var current = await ctx.ProductSnapshots
            .AsNoTracking()
            .Where(s => s.ProductId == entity.Id)
            .OrderByDescending(s => s.CreatedUtc)
            .Select(s => new { s.Id, s.SnapshotHash })
            .FirstOrDefaultAsync();

        if (current?.SnapshotHash == hash)
            return;

        ctx.ProductSnapshots.Add(new ProductSnapshot
        {
            ProductId        = entity.Id,
            PreviousSnapshotId = current?.Id,
            SnapshotJson     = json,
            SnapshotHash     = hash
        });
    }

    private async Task SnapshotAffectedProductsAsync(OosDbContext ctx, IEnumerable<Guid> productIds)
    {
        foreach (var productId in productIds)
        {
            var product = await BuildProductQuery(ctx, ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeMedia | ProductLocatorFlags.IncludeArchived | ProductLocatorFlags.IncludeHidden)
                .FirstOrDefaultAsync(p => p.Id == productId);
            if (product is null) continue;
            var options = await LoadOptionsIfRequested(ctx, productId, ProductLocatorFlags.IncludeOptions | ProductLocatorFlags.IncludeHidden);
            await StageSnapshotAsync(ctx, product, options);
        }
    }

    // ========================
    // Query helpers
    // ========================

    /// <summary>What <see cref="AddProduct"/> and <see cref="UpdateProduct"/> return: hidden items included, archived ones not.</summary>
    private const ProductLocatorFlags EditedProductFlags =
        ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeOptions | ProductLocatorFlags.IncludeHidden;

    /// <param name="hiddenGroups">From <see cref="HiddenProductGroupIdsAsync"/>. Only needed without
    /// <see cref="ProductLocatorFlags.IncludeHidden"/>.</param>
    private static IQueryable<Product> BuildProductQuery(OosDbContext ctx, ProductLocatorFlags flags, IReadOnlySet<Guid>? hiddenGroups = null)
    {
        IQueryable<Product> query = ctx.Products.Include(p => p.Group);
        if (!flags.HasFlag(ProductLocatorFlags.IncludeHidden))
        {
            var hidden = (hiddenGroups ?? throw new ArgumentNullException(nameof(hiddenGroups))).ToList();
            query = query.Where(p => (p.Flags & ProductFlags.Hidden) == 0 && (p.GroupId == null || !hidden.Contains(p.GroupId.Value)));
        }
        if (!flags.HasFlag(ProductLocatorFlags.IncludeArchived))
            query = query.Where(p => p.ArchivedUtc == null);
        if (flags.HasFlag(ProductLocatorFlags.IncludeVariants))
            query = query.Include(p => p.Variants);
        if (flags.HasFlag(ProductLocatorFlags.IncludeMedia))
            query = query.Include(p => p.CoverMedia).Include(p => p.Album);
        if  (flags.HasFlag(ProductLocatorFlags.IncludeSnapshot))
            query = query.Include(p => p.Snapshots);
        return query;
    }

    private static async Task<CatalogProductSnapshotDto?> LoadSnapshotIfRequested(OosDbContext ctx, Guid productId, ProductLocatorFlags flags)
    {
        if (!flags.HasFlag(ProductLocatorFlags.IncludeSnapshot))
            return null;

        var snapshot = await ctx.ProductSnapshots
            .AsNoTracking()
            .Where(s => s.ProductId == productId)
            .OrderByDescending(s => s.CreatedUtc)
            .FirstOrDefaultAsync();

        return snapshot is null ? null : new CatalogProductSnapshotDto(
            snapshot.Id,
            snapshot.ProductId,
            snapshot.PreviousSnapshotId,
            snapshot.SchemaVersion,
            snapshot.SnapshotJson,
            snapshot.SnapshotHash);
    }

    private static async Task<ICollection<CatalogProductOptionDto>?> LoadOptionsIfRequested(OosDbContext ctx, Guid productId, ProductLocatorFlags flags)
    {
        if (!flags.HasFlag(ProductLocatorFlags.IncludeOptions))
            return null;

        var links = await ctx.ProductOptions
            .Where(po => po.ProductId == productId)
            .Include(po => po.Option)
            .ToListAsync();

        return links
            .Where(po => (flags.HasFlag(ProductLocatorFlags.IncludeArchived) || po.Option!.ArchivedUtc is null)
                         && (flags.HasFlag(ProductLocatorFlags.IncludeHidden) || !po.Option!.Flags.HasFlag(OptionFlags.Hidden)))
            .Select(ToProductOptionDto).ToList();
    }

    private async Task<List<CatalogProductDto>> MapProducts(OosDbContext ctx, List<Product> entities, ProductLocatorFlags flags, IReadOnlySet<Guid> hiddenGroups)
    {
        var dtos = new List<CatalogProductDto>(entities.Count);
        foreach (var entity in entities)
        {
            var options = await LoadOptionsIfRequested(ctx, entity.Id, flags);
            var snapshot = await LoadSnapshotIfRequested(ctx, entity.Id, flags);
            dtos.Add(ToProductDto(entity, options, flags, hiddenGroups, snapshot));
        }
        return dtos;
    }

    private async Task<HashSet<Guid>> CollectGroupIds(OosDbContext ctx, Guid rootId, CatalogGroupType type, ProductLocatorFlags flags)
    {
        var ids = new HashSet<Guid> { rootId };
        if (flags.HasFlag(ProductLocatorFlags.CollapseChildrenGroupMembers))
            await AddDescendantIds(ctx, rootId, type, ids);
        if (flags.HasFlag(ProductLocatorFlags.CollapseParentGroupMembers))
            await AddAncestorIds(ctx, rootId, type, ids);
        return ids;
    }

    private static async Task AddDescendantIds(OosDbContext ctx, Guid groupId, CatalogGroupType type, HashSet<Guid> ids)
    {
        var childIds = type switch
        {
            CatalogGroupType.Product => await ctx.ProductGroups.Where(g => g.ParentId == groupId).Select(g => g.Id).ToListAsync(),
            CatalogGroupType.Option  => await ctx.OptionGroups.Where(g => g.ParentId == groupId).Select(g => g.Id).ToListAsync(),
            CatalogGroupType.Media   => await ctx.MediaGroups.Where(g => g.ParentId == groupId).Select(g => g.Id).ToListAsync(),
            CatalogGroupType.Variant => await ctx.VariantGroups.Where(g => g.ParentId == groupId).Select(g => g.Id).ToListAsync(),
            _                        => new List<Guid>()
        };
        foreach (var childId in childIds)
            if (ids.Add(childId))
                await AddDescendantIds(ctx, childId, type, ids);
    }

    private static async Task AddAncestorIds(OosDbContext ctx, Guid groupId, CatalogGroupType type, HashSet<Guid> ids)
    {
        var parentId = type switch
        {
            CatalogGroupType.Product => await ctx.ProductGroups.Where(g => g.Id == groupId).Select(g => g.ParentId).FirstOrDefaultAsync(),
            CatalogGroupType.Option  => await ctx.OptionGroups.Where(g => g.Id == groupId).Select(g => g.ParentId).FirstOrDefaultAsync(),
            CatalogGroupType.Media   => await ctx.MediaGroups.Where(g => g.Id == groupId).Select(g => g.ParentId).FirstOrDefaultAsync(),
            CatalogGroupType.Variant => await ctx.VariantGroups.Where(g => g.Id == groupId).Select(g => g.ParentId).FirstOrDefaultAsync(),
            _                        => null
        };
        if (parentId.HasValue && ids.Add(parentId.Value))
            await AddAncestorIds(ctx, parentId.Value, type, ids);
    }

    /// <summary>
    /// The product groups that are hidden, either themselves or because a group above them is.
    /// </summary>
    private static async Task<HashSet<Guid>> HiddenProductGroupIdsAsync(OosDbContext ctx)
    {
        var groups = await ctx.ProductGroups.AsNoTracking()
            .Select(g => new { g.Id, g.ParentId, g.Flags })
            .ToDictionaryAsync(g => g.Id);

        var hidden = new HashSet<Guid>();
        foreach (var group in groups.Values)
        {
            // Tracking what was visited keeps a parent loop in the data from hanging every read.
            var visited = new HashSet<Guid>();
            for (var current = group; current is not null && visited.Add(current.Id);
                 current = current.ParentId is { } parentId ? groups.GetValueOrDefault(parentId) : null)
            {
                if (!current.Flags.HasFlag(ProductGroupFlags.Hidden)) continue;
                hidden.Add(group.Id);
                break;
            }
        }
        return hidden;
    }

    private static bool IsHidden(Product product, IReadOnlySet<Guid> hiddenGroups) =>
        product.Flags.HasFlag(ProductFlags.Hidden) || product.GroupId is { } groupId && hiddenGroups.Contains(groupId);

    private static bool IsVisible(CatalogVisibility visibility, bool hidden, DateTimeOffset? archivedUtc) =>
        (!hidden || visibility.HasFlag(CatalogVisibility.IncludeHidden))
        && (archivedUtc is null || visibility.HasFlag(CatalogVisibility.IncludeArchived));

    private static IQueryable<Option> OptionQuery(OosDbContext ctx, CatalogVisibility visibility)
    {
        IQueryable<Option> query = ctx.Options;
        if (!visibility.HasFlag(CatalogVisibility.IncludeHidden))
            query = query.Where(o => (o.Flags & OptionFlags.Hidden) == 0);
        if (!visibility.HasFlag(CatalogVisibility.IncludeArchived))
            query = query.Where(o => o.ArchivedUtc == null);
        return query;
    }

    private static async Task<IEnumerable<CatalogGroupDto>> LoadGroupsAsync(OosDbContext ctx, CatalogGroupType type) => type switch
    {
        CatalogGroupType.Product => (await ctx.ProductGroups.AsNoTracking().ToListAsync()).Select(ToGroupDto),
        CatalogGroupType.Option  => (await ctx.OptionGroups.AsNoTracking().ToListAsync()).Select(ToGroupDto),
        CatalogGroupType.Media   => (await ctx.MediaGroups.AsNoTracking().ToListAsync()).Select(ToGroupDto),
        CatalogGroupType.Variant => (await ctx.VariantGroups.AsNoTracking().ToListAsync()).Select(ToGroupDto),
        _                        => []
    };

    // ========================
    // Update helpers
    // ========================

    private static CatalogResult? ValidateClear(CatalogClearFields clear, params (CatalogClearFields Field, bool Supplied)[] allowed)
    {
        var unknown = allowed.Aggregate(clear, (rest, a) => rest & ~a.Field);
        if (unknown != CatalogClearFields.None)
            return Fail(CatalogResultStatus.ValidationError, $"Can't be cleared here: {unknown}.");
        foreach (var (field, supplied) in allowed)
            if (supplied && clear.HasFlag(field))
                return Fail(CatalogResultStatus.ValidationError, $"{field} can't be both set and cleared.");
        return null;
    }

    /// <summary>Merges metadata keys. A JSON null removes its key.</summary>
    private static void ApplyMetadata(IReadOnlyDictionary<string, JsonElement>? metadata, Action<string, JsonElement> set, Func<string, bool> remove)
    {
        foreach (var (key, value) in metadata ?? new Dictionary<string, JsonElement>())
        {
            if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) remove(key);
            else set(key, value);
        }
    }

    /// <summary>
    /// Points the product at the cover media, album and group the DTO names, setting the navigations too so the
    /// snapshot taken before the save already has them. Returns an error if one can't be used.
    /// </summary>
    private static async Task<CatalogResult?> ApplyProductLinksAsync(OosDbContext ctx, Product entity, CatalogProductDto dto)
    {
        if (dto.CoverMedia?.Id is { } mediaId && mediaId != entity.CoverMediaId)
        {
            entity.CoverMedia = await ctx.Media.FirstOrDefaultAsync(m => m.Id == mediaId);
            if (entity.CoverMedia is null) return Fail(CatalogResultStatus.ValidationError, "The cover media does not exist.");
            entity.CoverMediaId = mediaId;
        }
        if (dto.MediaAlbum?.Id is { } albumId && albumId != entity.AlbumId)
        {
            entity.Album = await ctx.MediaGroups.FirstOrDefaultAsync(g => g.Id == albumId);
            if (entity.Album is null) return Fail(CatalogResultStatus.ValidationError, "The media album does not exist.");
            entity.AlbumId = albumId;
        }
        if (dto.CatalogProductGroup?.Id is { } groupId && groupId != entity.GroupId)
        {
            entity.Group = await ctx.ProductGroups.FirstOrDefaultAsync(g => g.Id == groupId);
            if (entity.Group is null) return Fail(CatalogResultStatus.ValidationError, "The product group does not exist.");
            if (entity.Group.ArchivedUtc is not null) return Fail(CatalogResultStatus.ValidationError, $"The product group '{entity.Group.Name}' is archived.");
            entity.GroupId = groupId;
        }
        return null;
    }

    /// <param name="groupId">The group getting the parent, or null for a new group.</param>
    private async Task<CatalogResult?> ValidateParentAsync(OosDbContext ctx, Guid? groupId, Guid parentId, CatalogGroupType type)
    {
        var parent = (await LoadGroupsAsync(ctx, type)).FirstOrDefault(g => g.Id == parentId);
        if (parent is null)
            return Fail(CatalogResultStatus.ValidationError, "The parent group does not exist.");
        if (parent.ArchivedUtc is not null)
            return Fail(CatalogResultStatus.ValidationError, $"The parent group '{parent.Name}' is archived.");
        if (groupId is { } id && (await CollectGroupIds(ctx, parentId, type, ProductLocatorFlags.CollapseParentGroupMembers)).Contains(id))
            return Fail(CatalogResultStatus.ValidationError, "A group can't be moved inside itself.");
        return null;
    }

    private static TGroup NewGroup<TGroup, TMember>(CatalogGroupDto dto)
        where TGroup : class, IGroupable<TGroup, TMember>, new()
        where TMember : class, IGroupMember<TGroup, TMember> =>
        new() { Name = dto.Name!, Description = dto.Description ?? string.Empty, ParentId = dto.ParentId, SortPriority = dto.SortPriority ?? 0 };

    private async Task<CatalogResult> PatchGroup<TGroup, TMember>(OosDbContext ctx, CatalogGroupType type, CatalogGroupDto dto, CatalogClearFields clear)
        where TGroup : class, IGroupable<TGroup, TMember>
        where TMember : class, IGroupMember<TGroup, TMember>
    {
        var entity = await ctx.Set<TGroup>().FindAsync(dto.Id!.Value);
        if (entity is null) return NotFound();

        if (dto.ParentId is { } parentId && parentId != entity.ParentId)
        {
            if (await ValidateParentAsync(ctx, entity.Id, parentId, type) is { } error) return error;
            entity.ParentId = parentId;
        }
        if (clear.HasFlag(CatalogClearFields.Parent)) entity.ParentId     = null;
        if (dto.Name        is not null)              entity.Name         = dto.Name;
        if (dto.Description is not null)              entity.Description  = dto.Description;
        if (dto.SortPriority.HasValue)                entity.SortPriority = dto.SortPriority.Value;

        return Ok();
    }

    private static async Task<CatalogResult> RemoveGroup<TGroup>(DbSet<TGroup> set, OosDbContext ctx, Guid id)
        where TGroup : class
    {
        var entity = await set.FindAsync(id);
        if (entity is null) return NotFound();
        set.Remove(entity);
        await ctx.SaveChangesAsync();
        return Ok();
    }

    private static void ApplyPricing(List<Variant> variants, decimal? price, decimal? strikePrice)
    {
        foreach (var v in variants)
        {
            if (price.HasValue)       v.Price       = price.Value;
            if (strikePrice.HasValue) v.StrikePrice = strikePrice;
        }
    }

    // ========================
    // DTO mapping
    // ========================

    private static CatalogProductDto ToProductDto(Product p, ICollection<CatalogProductOptionDto>? options, ProductLocatorFlags flags,
        IReadOnlySet<Guid> hiddenGroups, CatalogProductSnapshotDto? snapshot = null) =>
        new(
            p.Id,
            p.Name,
            p.Description,
            p.Keywords,
            flags.HasFlag(ProductLocatorFlags.IncludeMetadata) ? p.Metadata : null,
            flags.HasFlag(ProductLocatorFlags.IncludeVariants) ? p.Variants
                .Where(v => (flags.HasFlag(ProductLocatorFlags.IncludeArchived) || v.ArchivedUtc is null)
                            && (flags.HasFlag(ProductLocatorFlags.IncludeHidden) || !v.Flags.HasFlag(VariantFlags.Hidden)))
                .Select(ToVariantDto).ToList() : null,
            options,
            flags.HasFlag(ProductLocatorFlags.IncludeMedia) ? (p.CoverMedia is null ? null : ToMediaDto(p.CoverMedia)) : null,
            flags.HasFlag(ProductLocatorFlags.IncludeMedia) ? (p.Album is null ? null : ToGroupDto(p.Album)) : null,
            p.Group is null ? null : ToGroupDto(p.Group),
            snapshot,
            p.ArchivedUtc.HasValue,
            p.Flags,
            ToFlagStates(p.Flags),
            p.ArchivedUtc,
            p.GroupId is { } groupId && hiddenGroups.Contains(groupId)
        );

    private static readonly ProductFlags[] NamedProductFlags =
        Enum.GetValues<ProductFlags>().Where(f => f != ProductFlags.None).ToArray();

    /// <summary>Every named <see cref="ProductFlags"/> value, keyed by name, so frontends never decode the bitmask.</summary>
    private static IReadOnlyDictionary<string, bool> ToFlagStates(ProductFlags flags) =>
        NamedProductFlags.ToDictionary(f => f.ToString(), f => flags.HasFlag(f));

    private static CatalogVariantDto ToVariantDto(Variant v) =>
        new(v.Id, v.GroupId, v.ProductId, v.Name, v.Price, v.StrikePrice, v.Cost, v.Sku, v.Barcode,
            v.MetadataJson is null ? null : v.Metadata, v.Flags, v.ArchivedUtc);

    private static CatalogOptionDto ToOptionDto(Option o) =>
        new(o.Id, o.GroupId, o.Name, o.PriceDelta, o.Flags, o.MetadataJson is null ? null : o.Metadata, o.ArchivedUtc);

    private static CatalogProductOptionDto ToProductOptionDto(ProductOption po) =>
        new(po.ProductId, po.OptionId, po.DefaultState, po.PriceDeltaOverride,
            po.Option is null ? null : ToOptionDto(po.Option),
            po.Option is null && po.PriceDeltaOverride is null && po.DefaultState != ProductOptionDefaultState.Included
                ? null
                : po.EffectivePriceDelta);

    private static CatalogMediaDto ToMediaDto(Media m) =>
        new(m.Id, m.GroupId, m.Name, m.Description, m.Filepath, m.OriginalFileName,
            m.Extension, m.MimeType, m.MediaType, m.SizeBytes, m.Hash,
            m.MetadataJson is null ? null : m.Metadata);

    private static CatalogGroupDto ToGroupDto(ProductGroup g) =>
        new(g.Id, g.ParentId, g.Name, g.Description, g.SortPriority, g.Flags, g.ArchivedUtc);

    private static CatalogGroupDto ToGroupDto(OptionGroup g) =>
        new(g.Id, g.ParentId, g.Name, g.Description, g.SortPriority);

    private static CatalogGroupDto ToGroupDto(MediaGroup g) =>
        new(g.Id, g.ParentId, g.Name, g.Description, g.SortPriority);

    private static CatalogGroupDto ToGroupDto(VariantGroup g) =>
        new(g.Id, g.ParentId, g.Name, g.Description, g.SortPriority);

    // ========================
    // Result factories
    // ========================

    private static CatalogResult Ok()         => new();
    private static CatalogResult NotFound()   => new() { Status = CatalogResultStatus.NotFound };
    private static CatalogResult StorageError(Exception ex) => new() { Status = CatalogResultStatus.StorageError, Message = ex.Message };
    private static CatalogResult Fail(CatalogResultStatus status, string message) => new() { Status = status, Message = message };

    private static CatalogGroupQueryResult FailGroup(CatalogResultStatus status, string? message, CatalogGroupType groupType) =>
        new() { Status = status, Message = message, GroupType = groupType };

    private static CatalogProductQueryResult OkProduct(CatalogProductDto dto, ProductLocatorFlags flags = ProductLocatorFlags.None) =>
        new() { Results = [dto], WithFlags = flags };

    private static CatalogProductQueryResult OkProducts(IReadOnlyList<CatalogProductDto> dtos, ProductLocatorFlags flags) =>
        new() { Results = dtos, WithFlags = flags };

    private static CatalogProductQueryResult NotFoundProduct(ProductLocatorFlags flags = ProductLocatorFlags.None) =>
        new() { Status = CatalogResultStatus.NotFound, WithFlags = flags };

    private static CatalogProductQueryResult ErrorProduct(Exception ex, ProductLocatorFlags flags = ProductLocatorFlags.None) =>
        new() { Status = CatalogResultStatus.StorageError, Message = ex.Message, WithFlags = flags };
}