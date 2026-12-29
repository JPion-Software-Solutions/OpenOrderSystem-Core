using OpenOrderSystem.Core.Services.Catalog.Batches;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Dto;

namespace OpenOrderSystem.Core.Services.Catalog.Interfaces;

/// <summary>
/// Full read/write surface for the product catalog. Extends <see cref="IReadOnlyCatalog"/>
/// with mutating operations. Inject <see cref="IReadOnlyCatalog"/> when write access is not
/// required; use this interface when callers need to create, update, or delete catalog entities.
/// A single concrete implementation satisfies both interfaces.
/// </summary>
public interface ICatalogManager : IReadOnlyCatalog
{
    // -------------------------
    // Products
    // -------------------------

    /// <summary>
    /// Creates a new product in the catalog from the supplied DTO, along with any supplied
    /// variants and option links. Variants and option links follow the same rules as
    /// <see cref="UpdateProduct"/>; on create, a variant entry must not carry an <see cref="CatalogVariantDto.Id"/>.
    /// </summary>
    /// <param name="product">The product data to persist. <see cref="CatalogProductDto.Id"/> is ignored if set;
    /// a new identifier is assigned by the store.</param>
    /// <returns>A <see cref="CatalogProductQueryResult"/> containing the newly created product with its
    /// variants and option links, or a failure result.</returns>
    Task<CatalogProductQueryResult> AddProduct(CatalogProductDto product);

    /// <summary>
    /// Updates an existing product using the supplied DTO. Null product fields are left unchanged;
    /// use the clear parameter to empty one. A metadata key set to a JSON null is removed.
    /// </summary>
    /// <remarks>
    /// <para><see cref="CatalogProductDto.Variants"/> and <see cref="CatalogProductDto.Options"/> are
    /// left untouched when <see langword="null"/>. When supplied (even empty), each collection is treated
    /// as the complete set for the product:</para>
    /// <list type="bullet">
    /// <item><description>Variants with an <see cref="CatalogVariantDto.Id"/> belonging to this product are updated;
    /// variants without an Id are created; existing variants absent from the set are archived, hidden and internal ones included,
    /// so load the product with <see cref="ProductLocatorFlags.IncludeHidden"/> and
    /// <see cref="ProductLocatorFlags.IncludeInternal"/> before editing it. An archived variant
    /// in the set is updated and stays archived. An Id that does
    /// not belong to this product fails the whole update.</description></item>
    /// <item><description>Each variant entry is its <b>full state</b>: a <see langword="null"/>
    /// <see cref="CatalogVariantDto.StrikePrice"/>, <see cref="CatalogVariantDto.Cost"/>,
    /// <see cref="CatalogVariantDto.Sku"/>, <see cref="CatalogVariantDto.Barcode"/>,
    /// <see cref="CatalogVariantDto.GroupId"/>, or <see cref="CatalogVariantDto.Metadata"/> clears that value.
    /// Send back the complete variant, not a partial patch.</description></item>
    /// <item><description>Option links are matched by <see cref="CatalogProductOptionDto.OptionId"/>; links absent
    /// from the set are removed. The options themselves are never modified. Each link entry is its full state
    /// (<see langword="null"/> <see cref="CatalogProductOptionDto.DefaultState"/> means
    /// <c>Optional</c>, <see langword="null"/> <see cref="CatalogProductOptionDto.PriceDeltaOverride"/> clears it).</description></item>
    /// </list>
    /// <para>All changes are validated before anything is written and are saved together with a single snapshot.</para>
    /// </remarks>
    /// <param name="product">The product data to apply. <see cref="CatalogProductDto.Id"/> must be set
    /// to identify the target record.</param>
    /// <param name="clear">Fields to reset to empty.</param>
    /// <returns>A <see cref="CatalogProductQueryResult"/> containing the updated product with its variants and
    /// option links, or a failure result.</returns>
    Task<CatalogProductQueryResult> UpdateProduct(CatalogProductDto product, CatalogClearFields clear = CatalogClearFields.None);

    /// <summary>
    /// Archives the product identified by <see cref="CatalogProductDto.Id"/> in the supplied DTO.
    /// </summary>
    /// <param name="product">DTO whose <see cref="CatalogProductDto.Id"/> identifies the product to archive.</param>
    /// <returns>A <see cref="CatalogProductQueryResult"/> containing the archived product, or a failure result.</returns>
    Task<CatalogProductQueryResult> ArchiveProduct(CatalogProductDto product);

    /// <summary>
    /// Archives the product with the specified identifier. Products are never deleted: an archived
    /// product, with its variants, option links and snapshots, stays in the database so order history
    /// remains intact. It is excluded from every read unless <see cref="ProductLocatorFlags.IncludeArchived"/>
    /// is set. Archiving an already-archived product succeeds without change. No snapshot is written.
    /// </summary>
    /// <param name="productId">The unique identifier of the product to archive.</param>
    /// <returns>A <see cref="CatalogProductQueryResult"/> containing the archived product, or a failure result.</returns>
    Task<CatalogProductQueryResult> ArchiveProduct(Guid productId);

    /// <summary>
    /// Restores the archived product identified by <see cref="CatalogProductDto.Id"/> in the supplied DTO.
    /// </summary>
    /// <param name="product">DTO whose <see cref="CatalogProductDto.Id"/> identifies the product to restore.</param>
    /// <returns>A <see cref="CatalogProductQueryResult"/> containing the restored product, or a failure result.</returns>
    Task<CatalogProductQueryResult> RestoreProduct(CatalogProductDto product);

    /// <summary>
    /// Restores an archived product. It comes back hidden, so an old price doesn't go straight onto the menu.
    /// Restoring a product that is not archived succeeds without change.
    /// </summary>
    /// <param name="productId">The unique identifier of the product to restore.</param>
    /// <returns>A <see cref="CatalogProductQueryResult"/> containing the restored product, or a failure result.</returns>
    Task<CatalogProductQueryResult> RestoreProduct(Guid productId);

    // -------------------------
    // Variants
    // -------------------------

    /// <summary>
    /// Archives one variant without sending its product's whole variant list, and snapshots the product. The variant
    /// keeps its SKU. Archiving an already archived variant succeeds without change.
    /// </summary>
    /// <param name="variantId">The unique identifier of the variant to archive.</param>
    /// <returns>A <see cref="CatalogVariantQueryResult"/> containing the variant, or a failure result.</returns>
    Task<CatalogVariantQueryResult> ArchiveVariant(Guid variantId);

    /// <summary>
    /// Restores an archived variant, hidden, and snapshots its product. Restoring one that is not archived succeeds without change.
    /// </summary>
    /// <param name="variantId">The unique identifier of the variant to restore.</param>
    /// <returns>A <see cref="CatalogVariantQueryResult"/> containing the variant, or a failure result.</returns>
    Task<CatalogVariantQueryResult> RestoreVariant(Guid variantId);

    // -------------------------
    // Options
    // -------------------------

    /// <summary>
    /// Creates a new option in the catalog from the supplied DTO.
    /// </summary>
    /// <param name="option">The option data to persist. <see cref="CatalogOptionDto.Id"/> is ignored if set;
    /// a new identifier is assigned by the store.</param>
    /// <returns>A <see cref="CatalogOptionQueryResult"/> containing the new item with its assigned identifier, or a failure result.</returns>
    Task<CatalogOptionQueryResult> AddOption(CatalogOptionDto option);

    /// <summary>
    /// Updates an existing option using the supplied DTO. Null fields are left unchanged; use the clear parameter to empty one.
    /// </summary>
    /// <param name="option">The option data to apply. <see cref="CatalogOptionDto.Id"/> must be set
    /// to identify the target record.</param>
    /// <param name="clear">Fields to reset to empty.</param>
    /// <returns>A <see cref="CatalogResult"/> indicating success or failure.</returns>
    Task<CatalogResult> UpdateOption(CatalogOptionDto option, CatalogClearFields clear = CatalogClearFields.None);

    /// <summary>
    /// Archives an option: it is left out of reads and products, but its links to products are kept, so restoring it
    /// puts it back on them. Archiving an already archived option succeeds without change.
    /// </summary>
    /// <param name="optionId">The unique identifier of the option to archive.</param>
    /// <returns>A <see cref="CatalogOptionQueryResult"/> containing the option, or a failure result.</returns>
    Task<CatalogOptionQueryResult> ArchiveOption(Guid optionId);

    /// <summary>
    /// Restores an archived option, hidden. Restoring one that is not archived succeeds without change.
    /// </summary>
    /// <param name="optionId">The unique identifier of the option to restore.</param>
    /// <returns>A <see cref="CatalogOptionQueryResult"/> containing the option, or a failure result.</returns>
    Task<CatalogOptionQueryResult> RestoreOption(Guid optionId);

    // -------------------------
    // Media
    // -------------------------

    /// <summary>
    /// Registers a new media item in the catalog from the supplied DTO.
    /// </summary>
    /// <param name="media">The media data to persist. <see cref="CatalogMediaDto.Id"/> is ignored if set;
    /// a new identifier is assigned by the store.</param>
    /// <returns>A <see cref="CatalogMediaQueryResult"/> containing the new item with its assigned identifier, or a failure result.</returns>
    Task<CatalogMediaQueryResult> AddMedia(CatalogMediaDto media);

    /// <summary>
    /// Updates an existing media item using the supplied DTO. Null fields are left unchanged; use the clear parameter to empty one.
    /// </summary>
    /// <param name="media">The media data to apply. <see cref="CatalogMediaDto.Id"/> must be set
    /// to identify the target record.</param>
    /// <param name="clear">Fields to reset to empty.</param>
    /// <returns>A <see cref="CatalogResult"/> indicating success or failure.</returns>
    Task<CatalogResult> UpdateMedia(CatalogMediaDto media, CatalogClearFields clear = CatalogClearFields.None);

    /// <summary>
    /// Deletes the media item identified by <see cref="CatalogMediaDto.Id"/> in the supplied DTO.
    /// </summary>
    /// <param name="media">DTO whose <see cref="CatalogMediaDto.Id"/> identifies the media item to delete.</param>
    /// <returns>A <see cref="CatalogResult"/> indicating success or failure.</returns>
    Task<CatalogResult> DeleteMedia(CatalogMediaDto media);

    /// <summary>
    /// Deletes the media item with the specified identifier.
    /// </summary>
    /// <param name="mediaId">The unique identifier of the media item to delete.</param>
    /// <returns>A <see cref="CatalogResult"/> indicating success or failure.</returns>
    Task<CatalogResult> DeleteMedia(Guid mediaId);

    // -------------------------
    // Groups
    // -------------------------

    /// <summary>
    /// Creates a new group of the specified type from the supplied DTO.
    /// </summary>
    /// <param name="group">The group data to persist. <see cref="CatalogGroupDto.Id"/> is ignored if set;
    /// a new identifier is assigned by the store.</param>
    /// <param name="groupType">The catalog entity type this group will organize.</param>
    /// <returns>A <see cref="CatalogGroupQueryResult"/> containing the new item with its assigned identifier, or a failure result.</returns>
    Task<CatalogGroupQueryResult> AddGroup(CatalogGroupDto group, CatalogGroupType groupType);

    /// <summary>
    /// Updates an existing group using the supplied DTO. Null fields are left unchanged; use the clear parameter to empty one.
    /// </summary>
    /// <param name="group">The group data to apply. <see cref="CatalogGroupDto.Id"/> must be set
    /// to identify the target record.</param>
    /// <param name="groupType">The catalog entity type of the group being updated.</param>
    /// <param name="clear">Fields to reset to empty.</param>
    /// <returns>A <see cref="CatalogResult"/> indicating success or failure.</returns>
    Task<CatalogResult> UpdateGroup(CatalogGroupDto group, CatalogGroupType groupType, CatalogClearFields clear = CatalogClearFields.None);

    /// <summary>
    /// Deletes the group identified by <see cref="CatalogGroupDto.Id"/> in the supplied DTO.
    /// </summary>
    /// <param name="group">DTO whose <see cref="CatalogGroupDto.Id"/> identifies the group to delete.</param>
    /// <param name="groupType">The catalog entity type of the group being deleted.</param>
    /// <returns>A <see cref="CatalogResult"/> indicating success or failure.</returns>
    Task<CatalogResult> DeleteGroup(CatalogGroupDto group, CatalogGroupType groupType);

    /// <summary>
    /// Deletes the option, media or variant group with the specified identifier. Product groups can't be deleted;
    /// use <see cref="ArchiveProductGroup"/>.
    /// </summary>
    /// <param name="groupId">The unique identifier of the group to delete.</param>
    /// <param name="groupType">The catalog entity type of the group being deleted.</param>
    /// <returns>A <see cref="CatalogResult"/> indicating success or failure.</returns>
    Task<CatalogResult> DeleteGroup(Guid groupId, CatalogGroupType groupType);

    /// <summary>
    /// Archives a product group. Fails with <see cref="CatalogResultStatus.Conflict"/> while it still has active
    /// products or child groups. Product groups are never deleted.
    /// </summary>
    /// <param name="groupId">The unique identifier of the product group to archive.</param>
    /// <returns>A <see cref="CatalogGroupQueryResult"/> containing the group, or a failure result.</returns>
    Task<CatalogGroupQueryResult> ArchiveProductGroup(Guid groupId);

    /// <summary>
    /// Restores an archived product group, hidden. Fails with <see cref="CatalogResultStatus.Conflict"/> if its parent is
    /// still archived.
    /// </summary>
    /// <param name="groupId">The unique identifier of the product group to restore.</param>
    /// <returns>A <see cref="CatalogGroupQueryResult"/> containing the group, or a failure result.</returns>
    Task<CatalogGroupQueryResult> RestoreProductGroup(Guid groupId);

    // -------------------------
    // Status and tags
    // -------------------------

    /// <summary>
    /// Sets or clears one status on a product, variant or option. This is the only way to change the statuses of an
    /// existing item; updates ignore them. Works on archived items, and never writes a snapshot.
    /// </summary>
    /// <param name="type">Which one kind of item <paramref name="id"/> is.</param>
    /// <param name="id">The item.</param>
    /// <param name="status">The status to change. The others are left alone.</param>
    /// <param name="until">
    /// When it ends on its own, in any time zone (it is saved as UTC), <see cref="Data.DataModels.V2.Interfaces.Catalog.ICatalogEntry.Permanent"/> for no end, or
    /// <see langword="null"/> to clear it now. A date that has passed is a <see cref="CatalogResultStatus.ValidationError"/>.
    /// </param>
    Task<CatalogResult> SetStatus(CatalogItemType type, Guid id, CatalogStatus status, DateTimeOffset? until);

    /// <summary>
    /// Sets or clears one status on a product group, which then also applies to everything in it. Works like
    /// <see cref="SetStatus"/>. A group can't be <see cref="CatalogStatus.OutOfStock"/>.
    /// </summary>
    Task<CatalogResult> SetProductGroupStatus(Guid groupId, CatalogStatus status, DateTimeOffset? until);

    /// <summary>
    /// Puts a tag on a product, variant or option, or replaces its value if the tag is already there. Never writes a
    /// snapshot.
    /// </summary>
    /// <remarks>
    /// Tags tell code to do something with an item. Information about the item is metadata, which is set through the
    /// update methods.
    /// </remarks>
    /// <returns>
    /// <see cref="CatalogResultStatus.ValidationError"/> if the tag isn't declared, doesn't go on this kind of item, or
    /// its value isn't what the declaration says (see <see cref="Tags.CatalogTagAttribute"/>).
    /// </returns>
    Task<CatalogResult> SetTag(CatalogItemType type, Guid id, CatalogTagDto tag);

    /// <summary>
    /// Takes a tag off a product, variant or option. Succeeds if it isn't there, and works on tags that are no longer
    /// declared.
    /// </summary>
    Task<CatalogResult> RemoveTag(CatalogItemType type, Guid id, string key);

    // -------------------------
    // Variant pricing (bulk)
    // -------------------------

    /// <summary>
    /// Applies a uniform price and optional strike-price to all variants within the specified group.
    /// Targets the group by its unique identifier. Pass <see langword="null"/> for either price
    /// to leave that field unchanged on all members.
    /// </summary>
    /// <param name="variantGroupId">The unique identifier of the variant group whose members will be updated.</param>
    /// <param name="price">The new selling price to apply, or <see langword="null"/> to leave unchanged.</param>
    /// <param name="strikePrice">The new strike-through price to apply, or <see langword="null"/> to leave unchanged.</param>
    /// <returns>A <see cref="CatalogResult"/> indicating success or failure.</returns>
    Task<CatalogResult> UpdateVariantGroupPricing(Guid variantGroupId, decimal? price, decimal? strikePrice);

    /// <summary>
    /// Applies a uniform price and optional strike-price to all variants within the group(s)
    /// matching the specified name. Pass <see langword="null"/> for either price to leave
    /// that field unchanged on all members.
    /// </summary>
    /// <param name="variantGroupName">The name of the variant group(s) whose members will be updated.</param>
    /// <param name="price">The new selling price to apply, or <see langword="null"/> to leave unchanged.</param>
    /// <param name="strikePrice">The new strike-through price to apply, or <see langword="null"/> to leave unchanged.</param>
    /// <returns>A <see cref="CatalogResult"/> indicating success or failure.</returns>
    Task<CatalogResult> UpdateVariantGroupPricing(string variantGroupName, decimal? price, decimal? strikePrice);

    // -------------------------
    // Batches
    // -------------------------

    /// <summary>
    /// Applies a batch, all or nothing. Refused if anything it expects doesn't match the catalog as it is now.
    /// </summary>
    /// <returns>
    /// On success, the batch that undoes it (see <see cref="CatalogBatchResult.Undo"/>). Otherwise every problem found.
    /// </returns>
    Task<CatalogBatchResult> ApplyBatch(CatalogBatch batch);

    /// <summary>Finds out whether <see cref="ApplyBatch"/> would work right now, without changing anything.</summary>
    Task<CatalogBatchResult> CheckBatch(CatalogBatch batch);

    /// <summary>
    /// The names of everything already in the catalog that a batch mentions by ID, for showing the batch to people.
    /// Variants are named with their product, such as <c>Cheese Pizza (Large)</c>. IDs that don't exist are left out.
    /// </summary>
    /// <exception cref="Exception">The database couldn't be read.</exception>
    Task<IReadOnlyDictionary<Guid, string>> GetBatchNames(CatalogBatch batch);

    /// <summary>
    /// Reverses an applied batch. Anything changed since then is left alone and listed in
    /// <see cref="CatalogBatchResult.Skipped"/>, and the rest is put back.
    /// </summary>
    /// <param name="undo">The <see cref="CatalogBatchResult.Undo"/> of the applied batch.</param>
    Task<CatalogBatchResult> UndoBatch(CatalogBatch undo);
}
