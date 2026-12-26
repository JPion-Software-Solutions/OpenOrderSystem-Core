# Catalog Batches

A batch is a JSON file of catalog changes that are applied together, all or nothing. **Only the format and its checks
exist so far.** Nothing applies a batch yet.

**Source:** `Services/Catalog/Batches/`  
**Example:** [catalog-batch-example.json](catalog-batch-example.json) (a test keeps it valid)

| Type | Role |
|---|---|
| `CatalogBatch`, `CatalogBatchEntry`, `CatalogBatchChange` | The file as objects |
| `CatalogBatchJson` | `TryRead` and `Write`. Misspelled and repeated property names are refused, so a change is never dropped silently. |
| `CatalogBatchValidator` | `Validate(batch, tagRegistry)` returns every problem it finds, each with a path such as `update[0].values.Price` |

## What the validator checks

Everything that doesn't need the catalog: fields and their types, required fields on adds, statuses, tags against their
declarations, keys and what they refer to, and two entries about the same thing.

It can't tell whether an ID exists, a SKU is free or a `previous` value still matches. Those have to be checked when the
batch is applied.

## Rules that are easy to miss

- **Leaving out `previous` or `new` is not the same as null.** An update needs both. An add ignores `previous`.
- **Status dates need an offset**, such as `2027-01-04T05:00:00Z`. A date that has already passed is allowed, and counts
  as not set.
- **`IsArchived` can only go from true to false**, which restores something. Use a remove to archive it.
- **A tag that is no longer declared can be removed**, but not added or changed.
- **Variants and option links are only nested in a new product.** For an existing product they are entries of their own.

## Fields

| Type | `values` | `relations` |
|---|---|---|
| `product` | `Name`\*, `Description`, `Keywords`, `CoverMediaId`, `AlbumId`, `GroupId`, `IsArchived` | `GroupKey` |
| `variant` | `Name`\*, `Price`\*, `StrikePrice`, `Cost`, `Sku`, `Barcode`, `GroupId`, `IsArchived` | `ProductKey` (adds) |
| `option` | `Name`\*, `PriceDelta`, `GroupId`, `IsArchived` | |
| `productOption` | `DefaultState`, `PriceDeltaOverride` | `ProductKey`, `OptionKey` (adds) |
| `category` | `Name`\*, `Description`, `ParentId`, `SortPriority`, `IsArchived` | `ParentKey` |

\* Required on an add.
