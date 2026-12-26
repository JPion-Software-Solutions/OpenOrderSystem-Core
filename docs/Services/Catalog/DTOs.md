# Catalog DTOs

`Services/Catalog/Dto/`. All are immutable `record`s with nullable fields, so one shape works both
as a full read result and as a partial write payload. Use `with { … }` to modify one. Whether `null`
means "unchanged" or "clear" depends on the method (see
[ICatalogManager.md](ICatalogManager.md#update-semantics-at-a-glance)).

## `CatalogProductDto`

| Field | Read | Write |
|---|---|---|
| `Id` | Product ID | Required for update and delete; ignored on add |
| `Name`, `Description`, `Keywords` | Always populated | Null = unchanged (update); use `clear` to empty one. `Name` is required on add |
| `Metadata` | With `IncludeMetadata` | Keys are merged into the existing metadata; a JSON `null` removes the key |
| `Variants` | With `IncludeVariants` | Full-set sync ([rules](Product-Variant-And-Option-Sync.md)) |
| `Options` | With `IncludeOptions` | Full-set sync of option links ([rules](Product-Variant-And-Option-Sync.md)) |
| `CoverMedia` | With `IncludeMedia` | Only `.Id` is used |
| `MediaAlbum` | With `IncludeMedia` (a media group) | Only `.Id` is used |
| `CatalogProductGroup` | Always populated when the product has one | Only `.Id` is used |
| `CurrentSnapshot` | With `IncludeSnapshot` | Ignored |
| `IsArchived` | Always populated | Ignored. Use `ArchiveProduct` / `RestoreProduct` |
| `ArchivedUtc` | When it was archived, if it is | Ignored |
| `HiddenByGroup`, `InternalByGroup` | Always populated: whether its category, or one above it, is hidden or internal only | Ignored |
| `Status` | Always populated: its own active statuses (`CatalogStatusDto`) | Used on add; ignored on update. Use `SetStatus` |
| `Tags` | Always populated: declared tags, ordered by key | Used on add; ignored on update. Use `SetTag` / `RemoveTag` |

## `CatalogVariantDto`

`Id, GroupId, ProductId, Name, Price, StrikePrice, Cost, Sku, Barcode, Metadata, Status, Tags, ArchivedUtc`

- `Price` is the selling price. `StrikePrice` is an optional "was" price for display. `Cost` is internal.
- `Barcode` is a `Variant.BarcodeRecord(BarcodeSymbology Symbology, string Code)`.
- `GroupId` refers to a variant group (used for bulk pricing).
- `Status` and `Tags` are used for a new variant and ignored for an existing one; use `SetStatus` and `SetTag`. `ArchivedUtc` is read-only.
- When written through `UpdateProduct`, each entry is **full state** ([rules](Product-Variant-And-Option-Sync.md#rule-3-each-entry-is-full-state)).

## `CatalogProductOptionDto`

The link between a product and an option.

| Field | Read | Write |
|---|---|---|
| `ProductId` | The product | Optional; must match the product if set |
| `OptionId` | The option | Required |
| `DefaultState` | `Optional` or `Included` | Null = `Optional` |
| `PriceDeltaOverride` | Per-product price, if any | Null = clear (use the option's global price) |
| `Option` | The full `CatalogOptionDto` | Ignored |
| `EffectivePriceDelta` | What this option actually costs on this product: `0` if `Included`, otherwise the override if set, otherwise the option's `PriceDelta` | Ignored |

## `CatalogOptionDto`

`Id, GroupId, Name, PriceDelta, Status, Metadata, Tags, ArchivedUtc`. The option itself. `Status` and `Tags` are used on add and ignored on update. `PriceDelta` is the global default price; products can override it through their links.

## `CatalogMediaDto`

`Id, GroupId, Name, Description, Filepath, OriginalFileName, Extension, MimeType, MediaType, SizeBytes, Hash, Metadata`.
These are metadata only; the service never touches files on disk.

## `CatalogGroupDto`

`Id, ParentId, Name, Description, SortPriority, Status, ArchivedUtc, MaxSelections`. The same shape is used for every group type; `Status` and
`ArchivedUtc` are only set for product groups. `Status` is used on add and ignored on update; use `SetProductGroupStatus`.

`MaxSelections` is only for option groups: how many of the group's own options can be on one item, 1 or more. `null`
means any number. The [cart](../Ordering/CartServices/ICartService.md) enforces it.

## `CatalogStatusDto`

`Hidden, InternalOnly, OutOfStock`. Each is a `CatalogStatusPeriod(Until)` while that status is active, otherwise null, so a
frontend only checks whether it's there. `IsPermanent` means it has no end; don't show the date then.

## `CatalogTagDto`

`Key, Value`. `Value` is JSON, and left out when the tag has none. See [Status-And-Tags.md](Status-And-Tags.md#tags).

## `CatalogProductSnapshotDto`

`Id, ProductId, PreviousSnapshotId, SchemaVersion, SnapshotJson, SnapshotHash`. Read-only. See [Product-Snapshots.md](Product-Snapshots.md).
