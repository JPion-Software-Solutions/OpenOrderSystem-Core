# Catalog Service

The catalog owns everything a customer can order: products, their variants, options and how options
attach to products, media, the groups that organize all of these, and product snapshots.

**Source:** `Services/Catalog/`  
**Models:** `Data/DataModels/V2/Catalog/`

## Topics

| File | Covers |
|---|---|
| [IReadOnlyCatalog.md](IReadOnlyCatalog.md) | All read/lookup methods |
| [ICatalogManager.md](ICatalogManager.md) | All create/update/delete methods |
| [Product-Variant-And-Option-Sync.md](Product-Variant-And-Option-Sync.md) | How `AddProduct`/`UpdateProduct` handle variants and option links |
| [Product-Snapshots.md](Product-Snapshots.md) | What snapshots are, when they are created, how ordering uses them |
| [Status-And-Tags.md](Status-And-Tags.md) | Hidden, internal only, out of stock and archived; tags; when to use a tag or metadata |
| [Catalog-Batches.md](Catalog-Batches.md) | Changing many things at once from a file, and undoing it |
| [Results-Flags-And-Enums.md](Results-Flags-And-Enums.md) | `CatalogResult` and its statuses, query result types, `ProductLocatorFlags`, `CatalogGroupType` |
| [DTOs.md](DTOs.md) | Every catalog DTO and its field semantics |

## Interfaces

| Type | Role |
|---|---|
| `IReadOnlyCatalog` | Read-only surface. Inject this anywhere that only needs lookups (e.g. the cart service). |
| `ICatalogManager` | Extends `IReadOnlyCatalog` with mutations. Inject only where writes are needed (admin tooling). |
| `CatalogService` | The single implementation of both. |
| `ICatalogBatchStore` | Stores batches of changes with a start and an end (see [Catalog-Batches.md](Catalog-Batches.md)). |
| `ICatalogDataContext` | The catalog `DbSet`s. `OosDbContext` implements it. |

## How it works

- **A context per call.** `CatalogService` takes `IDbContextFactory<OosDbContext>` and creates and
  disposes a context in every method. It holds no state, so it is safe to register as scoped or singleton.
- **It never throws.** Every method catches exceptions and returns a result with
  `Status = StorageError` and the exception message. Always check `IsSuccess` or `Status`
  (see [Results-Flags-And-Enums.md](Results-Flags-And-Enums.md)).
- **DTOs in, DTOs out.** Callers never see EF entities. All DTO fields are nullable so one record shape
  serves both as a full read result and as a partial update payload.
- **Products, variants, options and product groups are archived, never deleted.** Archived items are left out of every
  read unless it asks for them (see [ICatalogManager.md](ICatalogManager.md#archiving-products)).
- **Hidden and internal-only items are left out of reads by default** too, and both can end on a set date (see
  [Status-And-Tags.md](Status-And-Tags.md)).
- **Tags drive behavior; metadata describes the item.** Tags have to be declared in code.
- **Snapshots are catalog-owned.** Product snapshots are written as a side effect of product
  mutations; no other service creates them (see [Product-Snapshots.md](Product-Snapshots.md)).

## Entity overview

| Entity | Notes |
|---|---|
| `Product` | Name, description, keywords, metadata, cover media, media album, product group, status dates, tags, `ArchivedUtc` (indexed; null while active). |
| `Variant` | Belongs to exactly one product. Holds price, strike price, cost, SKU (unique when set), barcode, metadata, optional variant group, status dates, tags, `ArchivedUtc`. |
| `Option` | Independent of products. Holds a global `PriceDelta`, metadata, status dates, tags and `ArchivedUtc`. |
| `ProductOption` | Join between a product and an option: `DefaultState` (Optional/Included) and an optional `PriceDeltaOverride`. Composite key `(ProductId, OptionId)`. |
| `Media` | File metadata (path, MIME type, size, hash, metadata). |
| `ProductGroup` / `OptionGroup` / `MediaGroup` / `VariantGroup` | Tree-shaped groups (`ParentId`, `SortPriority`), all implementing `IGroupable`. Membership is optional: a member's `GroupId` may be null. Variant groups can span products, which is what bulk pricing uses. Product groups also have `HiddenUntilUtc`, `InternalUntilUtc` and `ArchivedUtc`. |
| `ProductSnapshot` | Immutable JSON capture of a product graph, chained by `PreviousSnapshotId`. |

## Registration status

Registered by `AddOosCatalogServices` (`Services/__BuilderExtensions/OrderingBuilderExtensions.cs`), which
`AddOosOrderingServices` calls. It stands alone only for boot modes that need product data without ordering.
It also builds the singleton `ICatalogTagRegistry` by scanning the loaded assemblies, so load plugins first.
`CatalogService` is scoped, and `ICatalogManager`, `IReadOnlyCatalog` and `ICatalogBatchStore` resolve to the same instance.

## Known issues

- **Option and media changes do not re-snapshot.** See [Product-Snapshots.md](Product-Snapshots.md#when-snapshots-are-not-created).
- **Bulk pricing can't clear a strike price.** In `UpdateVariantGroupPricing`, null means "unchanged".
