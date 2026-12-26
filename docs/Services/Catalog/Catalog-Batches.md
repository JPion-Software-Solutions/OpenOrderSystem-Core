# Catalog Batches

A batch is a JSON file of catalog changes that are applied together, all or nothing, and can be undone. Batches can't be
stored or scheduled yet, and there are no screens for them.

**Source:** `Services/Catalog/Batches/` and `Services/Catalog/CatalogService.Batches.cs`  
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
- **Amounts can't have more than two decimals.** Prices are stored with two, so the rest would be rounded off and the
  undo wouldn't recognize the price.
- **Status dates need an offset**, such as `2027-01-04T05:00:00Z`. A date that has already passed is allowed, and counts
  as not set.
- **`IsArchived` can only go from true to false**, which restores something. Use a remove to archive it.
- **A tag that is no longer declared can be removed**, but not added or changed.
- **Variants and option links are only nested in a new product.** For an existing product they are entries of their own.

## Applying and undoing

| Method on `ICatalogManager` | What it does |
|---|---|
| `CheckBatch(batch)` | Does everything `ApplyBatch` does, then rolls back. Use it for previews. |
| `ApplyBatch(batch)` | Applies the batch in one transaction and returns the batch that undoes it. |
| `UndoBatch(undo)` | Puts back what it can, and lists the rest in `Skipped`. |

`ValidationError` means the batch itself is wrong. `Conflict` means it doesn't match the catalog, and `Problems` lists
every reason found. Nothing is saved in either case.

- **The caller has to keep `Undo`.** It isn't stored anywhere.
- **None of these check permissions.** The caller has to.
- **An undo skips single fields, not whole entries.** A price changed since the batch was applied stays, and the item's
  other fields go back.
- **An undo also changes items in the trash.** Otherwise one deleted during a sale would come back at the sale price.
- **Undoing an add archives it.** An archived variant keeps its SKU.
- **An undo has its own rules** (it can archive in an update), so pass it to `UndoBatch`, not `ApplyBatch`.
- **Each product whose content changed gets one snapshot**, including products that use a changed option.

## Fields

| Type | `values` | `relations` |
|---|---|---|
| `product` | `Name`\*, `Description`, `Keywords`, `CoverMediaId`, `AlbumId`, `GroupId`, `IsArchived` | `GroupKey` |
| `variant` | `Name`\*, `Price`\*, `StrikePrice`, `Cost`, `Sku`, `Barcode`, `GroupId`, `IsArchived` | `ProductKey` (adds) |
| `option` | `Name`\*, `PriceDelta`, `GroupId`, `IsArchived` | |
| `productOption` | `DefaultState`, `PriceDeltaOverride` | `ProductKey`, `OptionKey` (adds) |
| `category` | `Name`\*, `Description`, `ParentId`, `SortPriority`, `IsArchived` | `ParentKey` |

\* Required on an add.
