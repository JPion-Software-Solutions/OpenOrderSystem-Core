using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Catalog.Interfaces;
using OpenOrderSystem.Core.Services.Catalog.Tags;

namespace OpenOrderSystem.Core.Services.Catalog;

public partial class CatalogService : ICatalogManager, ICatalogBatchStore
{
    private readonly IDbContextFactory<OosDbContext> _contextFactory;
    private readonly ICatalogTagRegistry _tags;

    public CatalogService(IDbContextFactory<OosDbContext> contextFactory, ICatalogTagRegistry tags)
    {
        _contextFactory = contextFactory;
        _tags = tags;
    }

    // ===========================
    // IReadOnlyCatalog — Products
    // ===========================

    public async Task<CatalogProductQueryResult> FindProduct(Guid id, ProductLocatorFlags flags = ProductLocatorFlags.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var read = await LoadReadContextAsync(ctx, flags);
            var entity = await BuildProductQuery(ctx, flags, read).FirstOrDefaultAsync(p => p.Id == id);
            if (entity is null)
                return NotFoundProduct(flags);

            return OkProduct(await MapProductAsync(ctx, entity, flags, read), flags);
        }
        catch (Exception ex) { return ErrorProduct(ex, flags); }
    }

    public async Task<CatalogProductQueryResult> FindProduct(string name, ProductLocatorFlags flags = ProductLocatorFlags.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var read = await LoadReadContextAsync(ctx, flags);
            var entity = await BuildProductQuery(ctx, flags, read).FirstOrDefaultAsync(p => p.Name == name);
            if (entity is null)
                return NotFoundProduct(flags);

            return OkProduct(await MapProductAsync(ctx, entity, flags, read), flags);
        }
        catch (Exception ex) { return ErrorProduct(ex, flags); }
    }

    public async Task<CatalogProductQueryResult> FindProducts(Guid groupId, ProductLocatorFlags flags = ProductLocatorFlags.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var groupIds = await CollectGroupIds(ctx, groupId, CatalogGroupType.Product, flags);
            var read = await LoadReadContextAsync(ctx, flags);
            var entities = await BuildProductQuery(ctx, flags, read)
                .Where(p => p.GroupId.HasValue && groupIds.Contains(p.GroupId.Value))
                .ToListAsync();

            return OkProducts(await MapProducts(ctx, entities, flags, read), flags);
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

            var read = await LoadReadContextAsync(ctx, flags);
            var entities = await BuildProductQuery(ctx, flags, read)
                .Where(p => p.GroupId.HasValue && groupIds.Contains(p.GroupId.Value))
                .ToListAsync();

            return OkProducts(await MapProducts(ctx, entities, flags, read), flags);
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
            var read = await LoadReadContextAsync(ctx, flags);
            var entity = await BuildProductQuery(ctx, flags, read).FirstOrDefaultAsync(p => p.Id == product.Id.Value);
            if (entity is null)
                return NotFoundProduct(flags);

            return OkProduct(await MapProductAsync(ctx, entity, flags, read), flags);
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
            var read = await LoadReadContextAsync(ctx, visibility);
            var entity = await ctx.Variants.Include(v => v.Product).FirstOrDefaultAsync(v => v.Id == id);
            if (entity is null || !IsVisible(read, entity) || !IsVisible(read, entity.Product!, entity.Product!.GroupId))
                return new CatalogVariantQueryResult { Status = CatalogResultStatus.NotFound };

            await LoadTagItemsAsync(ctx, read);
            return new CatalogVariantQueryResult { Results = [ToVariantDto(entity, read)] };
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
            var read = await LoadReadContextAsync(ctx, visibility);
            var entity = await OptionQuery(ctx, read).FirstOrDefaultAsync(o => o.Id == id);
            await LoadTagItemsAsync(ctx, read);
            return entity is null
                ? new CatalogOptionQueryResult { Status = CatalogResultStatus.NotFound }
                : new CatalogOptionQueryResult { Results = [ToOptionDto(entity, read)] };
        }
        catch (Exception ex) { return new CatalogOptionQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogOptionQueryResult> FindOption(string name, CatalogVisibility visibility = CatalogVisibility.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var read = await LoadReadContextAsync(ctx, visibility);
            var entity = await OptionQuery(ctx, read).FirstOrDefaultAsync(o => o.Name == name);
            await LoadTagItemsAsync(ctx, read);
            return entity is null
                ? new CatalogOptionQueryResult { Status = CatalogResultStatus.NotFound }
                : new CatalogOptionQueryResult { Results = [ToOptionDto(entity, read)] };
        }
        catch (Exception ex) { return new CatalogOptionQueryResult { Status = CatalogResultStatus.StorageError, Message = ex.Message }; }
    }

    public async Task<CatalogOptionQueryResult> FindOptions(Guid groupId, CatalogVisibility visibility = CatalogVisibility.None)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var read = await LoadReadContextAsync(ctx, visibility);
            var entities = await OptionQuery(ctx, read).Where(o => o.GroupId == groupId).ToListAsync();
            await LoadTagItemsAsync(ctx, read);
            return new CatalogOptionQueryResult { Results = entities.Select(o => ToOptionDto(o, read)).ToList() };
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

            var read = await LoadReadContextAsync(ctx, visibility);
            var entities = await OptionQuery(ctx, read)
                .Where(o => o.GroupId.HasValue && groupIds.Contains(o.GroupId.Value))
                .ToListAsync();
            await LoadTagItemsAsync(ctx, read);
            return new CatalogOptionQueryResult { Results = entities.Select(o => ToOptionDto(o, read)).ToList() };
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
            var read = await LoadReadContextAsync(ctx, visibility);
            var results = (await LoadGroupsAsync(ctx, groupType))
                .Where(g => match(g) && IsVisible(read, read.HiddenGroups.Contains(g.Id!.Value), read.InternalGroups.Contains(g.Id.Value), g.ArchivedUtc is not null))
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
            var read = await LoadReadContextAsync(ctx, EditedProductFlags);
            if (ValidateStatus(product.Status) is { } statusError)
                return new CatalogProductQueryResult { Status = statusError.Status, Message = statusError.Message };
            if (await ValidateTagsAsync(ctx, CatalogItemType.Product, product.Tags) is { } tagError)
                return new CatalogProductQueryResult { Status = tagError.Status, Message = tagError.Message };

            var entity = new Product
            {
                Name        = product.Name,
                Description = product.Description,
                Keywords    = product.Keywords,
            };
            ApplyStatus(entity, product.Status);
            ApplyTags(entity, product.Tags);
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

            await LoadTagItemsAsync(ctx, read);
            var linkDtos = links.Where(po => po.Option?.ArchivedUtc is null).Select(po => ToProductOptionDto(po, read)).ToList();
            await StageSnapshotAsync(ctx, entity, linkDtos);
            await ctx.SaveChangesAsync();
            return OkProduct(ToProductDto(entity, linkDtos, EditedProductFlags, read), EditedProductFlags);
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
            var read = await LoadReadContextAsync(ctx, EditedProductFlags);
            // Archived products remain editable so they can be corrected before being restored.
            var entity = await BuildProductQuery(ctx, ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeMedia | AnyStatus)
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

            await LoadTagItemsAsync(ctx, read);
            var linkDtos = links.Where(po => po.Option?.ArchivedUtc is null).Select(po => ToProductOptionDto(po, read)).ToList();
            await StageSnapshotAsync(ctx, entity, linkDtos);
            await ctx.SaveChangesAsync();
            return OkProduct(ToProductDto(entity, linkDtos, EditedProductFlags, read), EditedProductFlags);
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
                SetArchived(entity, archived);
                await ctx.SaveChangesAsync();
            }
            return OkProduct(await MapProductAsync(ctx, entity, AnyStatus, await LoadReadContextAsync(ctx, AnyStatus)), AnyStatus);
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
                SetArchived(entity, archived);
                await SnapshotAffectedProductsAsync(ctx, [entity.ProductId]);
                await ctx.SaveChangesAsync();
            }
            var read = await LoadReadContextAsync(ctx, AnyStatus);
            await LoadTagItemsAsync(ctx, read);
            return new CatalogVariantQueryResult { Results = [ToVariantDto(entity, read)] };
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
            if (ValidateStatus(option.Status) is { } statusError)
                return new CatalogOptionQueryResult { Status = statusError.Status, Message = statusError.Message };
            if (await ValidateTagsAsync(ctx, CatalogItemType.Option, option.Tags) is { } tagError)
                return new CatalogOptionQueryResult { Status = tagError.Status, Message = tagError.Message };

            var entity = new Option
            {
                Name       = option.Name,
                PriceDelta = option.PriceDelta ?? 0m,
                GroupId    = option.GroupId,
            };
            ApplyStatus(entity, option.Status);
            ApplyTags(entity, option.Tags);
            ApplyMetadata(option.Metadata, entity.SetMetadata, entity.RemoveMetadata);
            ctx.Options.Add(entity);
            await ctx.SaveChangesAsync();
            var read = await LoadReadContextAsync(ctx, AnyStatus);
            await LoadTagItemsAsync(ctx, read);
            return new CatalogOptionQueryResult { Results = [ToOptionDto(entity, read)] };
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
                SetArchived(entity, archived);
                await ctx.SaveChangesAsync();
            }
            var read = await LoadReadContextAsync(ctx, AnyStatus);
            await LoadTagItemsAsync(ctx, read);
            return new CatalogOptionQueryResult { Results = [ToOptionDto(entity, read)] };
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

            if (ValidateStatus(group.Status, statusAllowed: groupType == CatalogGroupType.Product, stockAllowed: false) is { } statusError)
                return FailGroup(statusError.Status, statusError.Message, groupType);
            if (ValidateMaxSelections(group, groupType) is { } maxError)
                return FailGroup(maxError.Status, maxError.Message, groupType);

            CatalogGroupDto dto;
            switch (groupType)
            {
                case CatalogGroupType.Product:
                    var productGroup = NewGroup<ProductGroup, Product>(group);
                    ApplyStatus(productGroup, group.Status);
                    ctx.ProductGroups.Add(productGroup);
                    dto = ToGroupDto(productGroup);
                    break;
                case CatalogGroupType.Option:
                    var optionGroup = NewGroup<OptionGroup, Option>(group);
                    optionGroup.MaxSelections = group.MaxSelections;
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
        (CatalogClearFields, bool)[] clearable = groupType == CatalogGroupType.Option
            ? [(CatalogClearFields.Parent, group.ParentId.HasValue), (CatalogClearFields.MaxSelections, group.MaxSelections.HasValue)]
            : [(CatalogClearFields.Parent, group.ParentId.HasValue)];
        if (ValidateClear(clear, clearable) is { } clearError)
            return clearError;
        if (ValidateMaxSelections(group, groupType) is { } maxError)
            return maxError;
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

                SetArchived(entity, true);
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

                SetArchived(entity, false);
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

    // ==================================
    // ICatalogManager — Status and tags
    // ==================================

    public Task<CatalogResult> SetStatus(CatalogItemType type, Guid id, CatalogStatus status, DateTimeOffset? until) => type switch
    {
        CatalogItemType.Product => SetStatusAsync<Product>(id, status, until),
        CatalogItemType.Variant => SetStatusAsync<Variant>(id, status, until),
        CatalogItemType.Option  => SetStatusAsync<Option>(id, status, until),
        _                       => Task.FromResult(Fail(CatalogResultStatus.ValidationError, $"'{type}' isn't one kind of item."))
    };

    public Task<CatalogResult> SetProductGroupStatus(Guid groupId, CatalogStatus status, DateTimeOffset? until) =>
        SetStatusAsync<ProductGroup>(groupId, status, until);

    private Task<CatalogResult> SetStatusAsync<T>(Guid id, CatalogStatus status, DateTimeOffset? until) where T : class, ICatalogEntry =>
        EditAsync<T>(id, (_, entry) =>
        {
            if (until <= DateTimeOffset.UtcNow)
                return Task.FromResult<CatalogResult?>(Fail(CatalogResultStatus.ValidationError, "The end of a status must be in the future."));

            var untilUtc = until?.ToUniversalTime();
            switch (status)
            {
                case CatalogStatus.Hidden:       entry.HiddenUntilUtc   = untilUtc; break;
                case CatalogStatus.InternalOnly: entry.InternalUntilUtc = untilUtc; break;
                case CatalogStatus.OutOfStock when entry is ICatalogItem item: item.OutOfStockUntilUtc = untilUtc; break;
                default: return Task.FromResult<CatalogResult?>(Fail(CatalogResultStatus.ValidationError, $"{status} can't be set here."));
            }
            return Task.FromResult<CatalogResult?>(null);
        });

    public Task<CatalogResult> SetTag(CatalogItemType type, Guid id, CatalogTagDto tag) => type switch
    {
        CatalogItemType.Product => SetTagAsync<Product, ProductTag>(type, id, tag),
        CatalogItemType.Variant => SetTagAsync<Variant, VariantTag>(type, id, tag),
        CatalogItemType.Option  => SetTagAsync<Option, OptionTag>(type, id, tag),
        _                       => Task.FromResult(Fail(CatalogResultStatus.ValidationError, $"'{type}' isn't one kind of item."))
    };

    private Task<CatalogResult> SetTagAsync<T, TTag>(CatalogItemType type, Guid id, CatalogTagDto tag)
        where T : class, ICatalogItem<TTag> where TTag : CatalogTag, new() =>
        EditAsync<T>(id, async (ctx, item) =>
        {
            if (await ValidateTagsAsync(ctx, type, [tag]) is { } error) return error;
            ApplyTags(item, [tag]);
            return null;
        });

    public Task<CatalogResult> RemoveTag(CatalogItemType type, Guid id, string key) => type switch
    {
        CatalogItemType.Product => RemoveTagAsync<Product, ProductTag>(id, key),
        CatalogItemType.Variant => RemoveTagAsync<Variant, VariantTag>(id, key),
        CatalogItemType.Option  => RemoveTagAsync<Option, OptionTag>(id, key),
        _                       => Task.FromResult(Fail(CatalogResultStatus.ValidationError, $"'{type}' isn't one kind of item."))
    };

    private Task<CatalogResult> RemoveTagAsync<T, TTag>(Guid id, string key)
        where T : class, ICatalogItem<TTag> where TTag : CatalogTag, new() =>
        EditAsync<T>(id, (_, item) =>
        {
            item.Tags.RemoveAll(t => t.Key == key);
            return Task.FromResult<CatalogResult?>(null);
        });

    /// <summary>Loads one item, edits it and saves, unless <paramref name="edit"/> returns an error.</summary>
    private async Task<CatalogResult> EditAsync<T>(Guid id, Func<OosDbContext, T, Task<CatalogResult?>> edit) where T : class, ICatalogEntry
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            var entity = await ctx.Set<T>().FirstOrDefaultAsync(e => e.Id == id);
            if (entity is null) return NotFound();
            if (await edit(ctx, entity) is { } error) return error;
            await ctx.SaveChangesAsync();
            return Ok();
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
    private async Task<(CatalogResult? Error, Dictionary<Guid, Option> Options)> ValidateChildrenAsync(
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
                if (v.Id.HasValue) continue;
                // Only new variants use these.
                if ((ValidateStatus(v.Status) ?? await ValidateTagsAsync(ctx, CatalogItemType.Variant, v.Tags)) is { } newVariantError)
                    return (newVariantError, options);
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
    private void ApplyVariants(OosDbContext ctx, Product entity, ICollection<CatalogVariantDto> dtos)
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
                target = new Variant { ProductId = entity.Id };
                ApplyStatus(target, dto.Status);
                ApplyTags(target, dto.Tags);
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
        var flags = ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeMedia | ProductLocatorFlags.IncludeMetadata | ProductLocatorFlags.IncludeHidden | ProductLocatorFlags.IncludeInternal;
        // Statuses, tags, archive state and the category are operational state, not product content, so they never
        // produce a new snapshot. Hidden and internal variants are included, archived ones aren't.
        var dto = ToProductDto(entity, options, flags, new ReadContext(ToVisibility(flags)));
        dto = dto with
        {
            IsArchived = null, ArchivedUtc = null, Status = null, Tags = null, HiddenByGroup = null, InternalByGroup = null, CatalogProductGroup = null,
            Variants = dto.Variants?.Select(v => v with { Status = null, Tags = null }).ToList(),
            Options = dto.Options?.Select(o => o with { Option = o.Option is null ? null : o.Option with { Status = null, Tags = null } }).ToList()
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
        var read = await LoadReadContextAsync(ctx, EditedProductFlags);
        foreach (var productId in productIds)
        {
            var product = await BuildProductQuery(ctx, ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeMedia | AnyStatus)
                .FirstOrDefaultAsync(p => p.Id == productId);
            if (product is null) continue;
            var options = await LoadOptionsIfRequested(ctx, productId, EditedProductFlags, read);
            await StageSnapshotAsync(ctx, product, options);
        }
    }

    // ========================
    // Query helpers
    // ========================

    /// <summary>What <see cref="AddProduct"/> and <see cref="UpdateProduct"/> return: hidden and internal items included, archived ones not.</summary>
    private const ProductLocatorFlags EditedProductFlags =
        ProductLocatorFlags.IncludeVariants | ProductLocatorFlags.IncludeOptions | ProductLocatorFlags.IncludeHidden | ProductLocatorFlags.IncludeInternal;

    private const ProductLocatorFlags AnyStatus =
        ProductLocatorFlags.IncludeHidden | ProductLocatorFlags.IncludeInternal | ProductLocatorFlags.IncludeArchived;

    /// <summary>
    /// What one operation needs to decide who can see what: what the caller asked to include, and which categories are hidden or internal, themselves or because one above them is.
    /// </summary>
    private sealed class ReadContext(CatalogVisibility visibility)
    {
        public CatalogVisibility Visibility { get; } = visibility;
        public HashSet<Guid> HiddenGroups { get; } = [];
        public HashSet<Guid> InternalGroups { get; } = [];

        /// <summary>Items in tag values that <see cref="LoadTagItemsAsync"/> has looked up.</summary>
        public HashSet<CatalogItemRef> CheckedTagItems { get; } = [];

        /// <summary>The ones among <see cref="CheckedTagItems"/> this read may return.</summary>
        public HashSet<CatalogItemRef> VisibleTagItems { get; } = [];
    }

    private static CatalogVisibility ToVisibility(ProductLocatorFlags flags) =>
        (flags.HasFlag(ProductLocatorFlags.IncludeHidden) ? CatalogVisibility.IncludeHidden : 0)
        | (flags.HasFlag(ProductLocatorFlags.IncludeInternal) ? CatalogVisibility.IncludeInternal : 0)
        | (flags.HasFlag(ProductLocatorFlags.IncludeArchived) ? CatalogVisibility.IncludeArchived : 0);

    /// <param name="read">Only needed without <see cref="ProductLocatorFlags.IncludeHidden"/> or
    /// <see cref="ProductLocatorFlags.IncludeInternal"/>.</param>
    private static IQueryable<Product> BuildProductQuery(OosDbContext ctx, ProductLocatorFlags flags, ReadContext? read = null)
    {
        IQueryable<Product> query = ctx.Products.Include(p => p.Group).AsSingleQuery();
        if (!flags.HasFlag(ProductLocatorFlags.IncludeHidden))
            query = OutsideGroups(WhereNotHidden(query), Required(read).HiddenGroups);
        if (!flags.HasFlag(ProductLocatorFlags.IncludeInternal))
            query = OutsideGroups(WhereNotInternal(query), Required(read).InternalGroups);
        if (!flags.HasFlag(ProductLocatorFlags.IncludeArchived))
            query = query.Where(p => p.ArchivedUtc == null);
        if (flags.HasFlag(ProductLocatorFlags.IncludeVariants))
            query = query.Include(p => p.Variants);
        if (flags.HasFlag(ProductLocatorFlags.IncludeMedia))
            query = query.Include(p => p.CoverMedia).Include(p => p.Album);
        if  (flags.HasFlag(ProductLocatorFlags.IncludeSnapshot))
            query = query.Include(p => p.Snapshots);
        return query;

        static ReadContext Required(ReadContext? read) => read ?? throw new ArgumentNullException(nameof(read));

        static IQueryable<Product> OutsideGroups(IQueryable<Product> products, HashSet<Guid> groups)
        {
            var ids = groups.ToList();
            return products.Where(p => p.GroupId == null || !ids.Contains(p.GroupId.Value));
        }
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

    private async Task<ICollection<CatalogProductOptionDto>?> LoadOptionsIfRequested(OosDbContext ctx, Guid productId, ProductLocatorFlags flags, ReadContext read)
    {
        if (!flags.HasFlag(ProductLocatorFlags.IncludeOptions))
            return null;

        var links = await ctx.ProductOptions
            .Where(po => po.ProductId == productId)
            .Include(po => po.Option)
            .ToListAsync();

        await LoadTagItemsAsync(ctx, read);
        return links.Where(po => IsVisible(read, po.Option!)).Select(po => ToProductOptionDto(po, read)).ToList();
    }

    private async Task<List<CatalogProductDto>> MapProducts(OosDbContext ctx, List<Product> entities, ProductLocatorFlags flags, ReadContext read)
    {
        var dtos = new List<CatalogProductDto>(entities.Count);
        foreach (var entity in entities)
            dtos.Add(await MapProductAsync(ctx, entity, flags, read));
        return dtos;
    }

    private async Task<CatalogProductDto> MapProductAsync(OosDbContext ctx, Product entity, ProductLocatorFlags flags, ReadContext read)
    {
        var options = await LoadOptionsIfRequested(ctx, entity.Id, flags, read);
        var snapshot = await LoadSnapshotIfRequested(ctx, entity.Id, flags);
        await LoadTagItemsAsync(ctx, read);
        return ToProductDto(entity, options, flags, read, snapshot);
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

    private Task<ReadContext> LoadReadContextAsync(OosDbContext ctx, ProductLocatorFlags flags) => LoadReadContextAsync(ctx, ToVisibility(flags));

    private async Task<ReadContext> LoadReadContextAsync(OosDbContext ctx, CatalogVisibility visibility)
    {
        var read = new ReadContext(visibility);
        var groups = await ctx.ProductGroups.AsNoTracking().ToDictionaryAsync(g => g.Id);

        foreach (var group in groups.Values)
        {
            // Tracking what was visited keeps a parent loop in the data from hanging every read.
            var visited = new HashSet<Guid>();
            for (var current = group; current is not null && visited.Add(current.Id);
                 current = current.ParentId is { } parentId ? groups.GetValueOrDefault(parentId) : null)
            {
                ICatalogEntry entry = current;
                if (entry.IsHidden) read.HiddenGroups.Add(group.Id);
                if (entry.IsInternal) read.InternalGroups.Add(group.Id);
            }
        }
        return read;
    }

    /// <summary>
    /// Looks up the items named in the values of every tag loaded so far, so mapping can leave out the ones this read
    /// may not return. Call before mapping anything that has tags.
    /// </summary>
    private async Task LoadTagItemsAsync(OosDbContext ctx, ReadContext read)
    {
        var added = ctx.ChangeTracker.Entries<CatalogTag>()
            .Where(e => e.State != EntityState.Deleted)
            .SelectMany(e => TagItems(e.Entity))
            .Where(read.CheckedTagItems.Add)
            .ToLookup(i => i.Type, i => i.Id);
        if (added.Count == 0) return;

        // Only their statuses matter here, so their own tags aren't loaded.
        var ids = added[CatalogItemType.Product].ToList();
        if (ids.Count > 0)
            foreach (var p in await ctx.Products.AsNoTracking().IgnoreAutoIncludes().Where(p => ids.Contains(p.Id)).ToListAsync())
                if (IsVisible(read, p, p.GroupId))
                    read.VisibleTagItems.Add(new(CatalogItemType.Product, p.Id));

        ids = added[CatalogItemType.Variant].ToList();
        if (ids.Count > 0)
            foreach (var v in await ctx.Variants.AsNoTracking().IgnoreAutoIncludes().Include(v => v.Product).Where(v => ids.Contains(v.Id)).ToListAsync())
                if (IsVisible(read, v) && IsVisible(read, v.Product!, v.Product!.GroupId))
                    read.VisibleTagItems.Add(new(CatalogItemType.Variant, v.Id));

        ids = added[CatalogItemType.Option].ToList();
        if (ids.Count > 0)
            foreach (var o in await ctx.Options.AsNoTracking().IgnoreAutoIncludes().Where(o => ids.Contains(o.Id)).ToListAsync())
                if (IsVisible(read, o))
                    read.VisibleTagItems.Add(new(CatalogItemType.Option, o.Id));
    }

    /// <summary>The items in a tag's value, or none if the tag isn't declared to hold any.</summary>
    private IReadOnlyList<CatalogItemRef> TagItems(CatalogTag tag) =>
        _tags.TryGet(tag.Key, out var declared) && declared.ValueType == CatalogTagValueType.Items
        && CatalogTagValues.Parse(tag.ValueJson) is { } value
            ? CatalogTagValues.ToItems(value) ?? []
            : [];

    /// <param name="groupId">The product group whose statuses also apply, if any.</param>
    private static bool IsVisible(ReadContext read, ICatalogEntry entry, Guid? groupId = null) =>
        IsVisible(read,
            entry.IsHidden || groupId is { } h && read.HiddenGroups.Contains(h),
            entry.IsInternal || groupId is { } i && read.InternalGroups.Contains(i),
            entry.IsArchived);

    private static bool IsVisible(ReadContext read, bool hidden, bool internalOnly, bool archived) =>
        (!hidden || read.Visibility.HasFlag(CatalogVisibility.IncludeHidden))
        && (!internalOnly || read.Visibility.HasFlag(CatalogVisibility.IncludeInternal))
        && (!archived || read.Visibility.HasFlag(CatalogVisibility.IncludeArchived));

    // ICatalogEntry.IsHidden and IsInternal as queries, since the database can't run those.

    private static IQueryable<T> WhereNotHidden<T>(IQueryable<T> query) where T : class, ICatalogEntry
    {
        var now = DateTimeOffset.UtcNow;
        return query.Where(e => e.HiddenUntilUtc == null || e.HiddenUntilUtc <= now);
    }

    private static IQueryable<T> WhereNotInternal<T>(IQueryable<T> query) where T : class, ICatalogEntry
    {
        var now = DateTimeOffset.UtcNow;
        return query.Where(e => e.InternalUntilUtc == null || e.InternalUntilUtc <= now);
    }

    private static IQueryable<Option> OptionQuery(OosDbContext ctx, ReadContext read)
    {
        IQueryable<Option> query = ctx.Options;
        if (!read.Visibility.HasFlag(CatalogVisibility.IncludeHidden))
            query = WhereNotHidden(query);
        if (!read.Visibility.HasFlag(CatalogVisibility.IncludeInternal))
            query = WhereNotInternal(query);
        if (!read.Visibility.HasFlag(CatalogVisibility.IncludeArchived))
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

    private static CatalogResult? ValidateStatus(CatalogStatusDto? status, bool statusAllowed = true, bool stockAllowed = true)
    {
        CatalogStatusPeriod?[] periods = [status?.Hidden, status?.InternalOnly, status?.OutOfStock];
        if (!statusAllowed && periods.Any(p => p is not null))
            return Fail(CatalogResultStatus.ValidationError, "Only product groups have statuses.");
        if (!stockAllowed && status?.OutOfStock is not null)
            return Fail(CatalogResultStatus.ValidationError, "A product group can't be out of stock.");
        return periods.Any(p => p?.Until <= DateTimeOffset.UtcNow)
            ? Fail(CatalogResultStatus.ValidationError, "The end of a status must be in the future.")
            : null;
    }

    /// <summary>Sets the statuses of a new entry, in UTC. Must be called after validation.</summary>
    private static void ApplyStatus(ICatalogEntry entry, CatalogStatusDto? status)
    {
        entry.HiddenUntilUtc   = status?.Hidden?.Until.ToUniversalTime();
        entry.InternalUntilUtc = status?.InternalOnly?.Until.ToUniversalTime();
        if (entry is ICatalogItem item)
            item.OutOfStockUntilUtc = status?.OutOfStock?.Until.ToUniversalTime();
    }

    /// <summary>Archives an entry, or restores it hidden, so an old price doesn't go straight back on the menu.</summary>
    private static void SetArchived(ICatalogEntry entry, bool archived)
    {
        entry.ArchivedUtc = archived ? DateTimeOffset.UtcNow : null;
        if (!archived) entry.HiddenUntilUtc = ICatalogEntry.Permanent;
    }

    private async Task<CatalogResult?> ValidateTagsAsync(OosDbContext ctx, CatalogItemType type, IReadOnlyCollection<CatalogTagDto>? tags)
    {
        if (tags is null) return null;
        if (tags.Select(t => t.Key).Distinct().Count() != tags.Count)
            return Fail(CatalogResultStatus.ValidationError, "Duplicate tag in request.");

        foreach (var tag in tags)
        {
            if (!_tags.TryGet(tag.Key, out var declared))
                return Fail(CatalogResultStatus.ValidationError, $"'{tag.Key}' is not a known tag.");
            if (!declared.AppliesTo.HasFlag(type))
                return Fail(CatalogResultStatus.ValidationError, $"The tag '{tag.Key}' can't be used on a {type.ToString().ToLowerInvariant()}.");
            if (CatalogTagValues.Validate(declared, tag.Value) is { } problem)
                return Fail(CatalogResultStatus.ValidationError, problem);
            if (declared.ValueType != CatalogTagValueType.Items || !CatalogTagValues.HasValue(tag.Value)) continue;

            var items = CatalogTagValues.ToItems(tag.Value!.Value)!.ToLookup(i => i.Type, i => i.Id);
            var products = items[CatalogItemType.Product].ToList();
            var variants = items[CatalogItemType.Variant].ToList();
            var options  = items[CatalogItemType.Option].ToList();
            if (products.Count > 0 && await ctx.Products.CountAsync(p => products.Contains(p.Id)) != products.Count
                || variants.Count > 0 && await ctx.Variants.CountAsync(v => variants.Contains(v.Id)) != variants.Count
                || options.Count > 0 && await ctx.Options.CountAsync(o => options.Contains(o.Id)) != options.Count)
                return Fail(CatalogResultStatus.ValidationError, $"The tag '{tag.Key}' lists an item that does not exist.");
        }
        return null;
    }

    /// <summary>Adds tags, or replaces their values. Must be called after validation.</summary>
    private void ApplyTags<TTag>(ICatalogItem<TTag> item, IReadOnlyCollection<CatalogTagDto>? tags) where TTag : CatalogTag, new()
    {
        foreach (var dto in tags ?? [])
        {
            var tag = item.Tags.FirstOrDefault(t => t.Key == dto.Key);
            if (tag is null)
                item.Tags.Add(tag = new TTag { Key = dto.Key });

            if (!CatalogTagValues.HasValue(dto.Value))
                tag.ValueJson = null;
            else if (_tags.TryGet(dto.Key, out var declared) && declared.ValueType == CatalogTagValueType.Items)
                tag.ValueJson = CatalogTagValues.FromItems(CatalogTagValues.ToItems(dto.Value!.Value)!).GetRawText();
            else
                tag.ValueJson = dto.Value!.Value.GetRawText();
        }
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
        if (entity is OptionGroup options)
        {
            if (clear.HasFlag(CatalogClearFields.MaxSelections)) options.MaxSelections = null;
            if (dto.MaxSelections.HasValue)                      options.MaxSelections = dto.MaxSelections;
        }

        return Ok();
    }

    private static CatalogResult? ValidateMaxSelections(CatalogGroupDto group, CatalogGroupType type) => group.MaxSelections switch
    {
        null                                       => null,
        _ when type != CatalogGroupType.Option     => Fail(CatalogResultStatus.ValidationError, "Only option groups limit how many can be chosen."),
        < 1                                        => Fail(CatalogResultStatus.ValidationError, "MaxSelections must be 1 or more. Leave it empty for no limit."),
        _                                          => null
    };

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

    private CatalogProductDto ToProductDto(Product p, ICollection<CatalogProductOptionDto>? options, ProductLocatorFlags flags,
        ReadContext read, CatalogProductSnapshotDto? snapshot = null) =>
        new(
            p.Id,
            p.Name,
            p.Description,
            p.Keywords,
            flags.HasFlag(ProductLocatorFlags.IncludeMetadata) ? p.Metadata : null,
            flags.HasFlag(ProductLocatorFlags.IncludeVariants)
                ? p.Variants.Where(v => IsVisible(read, v)).Select(v => ToVariantDto(v, read)).ToList()
                : null,
            options,
            flags.HasFlag(ProductLocatorFlags.IncludeMedia) ? (p.CoverMedia is null ? null : ToMediaDto(p.CoverMedia)) : null,
            flags.HasFlag(ProductLocatorFlags.IncludeMedia) ? (p.Album is null ? null : ToGroupDto(p.Album)) : null,
            p.Group is null ? null : ToGroupDto(p.Group),
            snapshot,
            p.ArchivedUtc.HasValue,
            ToStatusDto(p),
            ToTagDtos(p.Tags, read),
            p.ArchivedUtc,
            p.GroupId is { } hiddenId && read.HiddenGroups.Contains(hiddenId),
            p.GroupId is { } internalId && read.InternalGroups.Contains(internalId)
        );

    private static CatalogStatusDto ToStatusDto(ICatalogEntry entry) => new(
        entry.IsHidden ? new(entry.HiddenUntilUtc!.Value) : null,
        entry.IsInternal ? new(entry.InternalUntilUtc!.Value) : null,
        entry is ICatalogItem { IsOutOfStock: true } item ? new(item.OutOfStockUntilUtc!.Value) : null);

    /// <summary>
    /// Tags that are no longer declared are left out, and so are listed items this read may not return. A tag that
    /// needs a list is left out with the last of them.
    /// </summary>
    private List<CatalogTagDto> ToTagDtos(IEnumerable<CatalogTag> tags, ReadContext read)
    {
        var dtos = new List<CatalogTagDto>();
        foreach (var tag in tags.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (!_tags.TryGet(tag.Key, out var declared)) continue;

            var value = CatalogTagValues.Parse(tag.ValueJson);
            if (declared.ValueType == CatalogTagValueType.Items)
            {
                var items = TagItems(tag).Where(read.VisibleTagItems.Contains).ToList();
                if (items.Count == 0 && declared.ValueRequired) continue;
                value = items.Count == 0 ? null : CatalogTagValues.FromItems(items);
            }
            dtos.Add(new CatalogTagDto(tag.Key, value));
        }
        return dtos;
    }

    private CatalogVariantDto ToVariantDto(Variant v, ReadContext read) =>
        new(v.Id, v.GroupId, v.ProductId, v.Name, v.Price, v.StrikePrice, v.Cost, v.Sku, v.Barcode,
            v.MetadataJson is null ? null : v.Metadata, ToStatusDto(v), ToTagDtos(v.Tags, read), v.ArchivedUtc);

    private CatalogOptionDto ToOptionDto(Option o, ReadContext read) =>
        new(o.Id, o.GroupId, o.Name, o.PriceDelta, ToStatusDto(o), o.MetadataJson is null ? null : o.Metadata,
            ToTagDtos(o.Tags, read), o.ArchivedUtc);

    private CatalogProductOptionDto ToProductOptionDto(ProductOption po, ReadContext read) =>
        new(po.ProductId, po.OptionId, po.DefaultState, po.PriceDeltaOverride,
            po.Option is null ? null : ToOptionDto(po.Option, read),
            po.Option is null && po.PriceDeltaOverride is null && po.DefaultState != ProductOptionDefaultState.Included
                ? null
                : po.EffectivePriceDelta);

    private static CatalogMediaDto ToMediaDto(Media m) =>
        new(m.Id, m.GroupId, m.Name, m.Description, m.Filepath, m.OriginalFileName,
            m.Extension, m.MimeType, m.MediaType, m.SizeBytes, m.Hash,
            m.MetadataJson is null ? null : m.Metadata);

    private static CatalogGroupDto ToGroupDto(ProductGroup g) =>
        new(g.Id, g.ParentId, g.Name, g.Description, g.SortPriority, ToStatusDto(g), g.ArchivedUtc);

    private static CatalogGroupDto ToGroupDto(OptionGroup g) =>
        new(g.Id, g.ParentId, g.Name, g.Description, g.SortPriority, MaxSelections: g.MaxSelections);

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