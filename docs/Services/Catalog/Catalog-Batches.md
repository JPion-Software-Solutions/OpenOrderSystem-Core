# Catalog Batches

A batch is a JSON file of catalog changes that are applied together, all or nothing, and can be undone. Batches can be
stored with a start and an end, and a job runs them on time. The dashboard has a dialog to review, apply and schedule
them, but no catalog page uses it yet.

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
- **An option group can be added and updated, but not removed.** It has no trash to go to. Undoing an add deletes it,
  unless other options have been put in it since.
- **Variants and option links are only nested in a new product.** For an existing product they are entries of their own.

## Changing the format

The server refuses any version but `CatalogBatch.CurrentVersion`, and that goes for stored batches and undos too. So a
new version is only for changes that would break them:

- **Additions stay in version 1**: a new entry type, field, relation or status.
- **Renames, removals and changes of meaning need a new version**, and the server has to keep reading the old one.
  Making an optional field required counts as a change of meaning.

`CatalogBatchFormatTests` fails when the names or field types in version 1 change. It can't see stricter rules, such as
a new length limit.

## Building batches in the dashboard

**Source:** `Ui/static/js/dashboard/catalog/`

| File | Role |
|---|---|
| `batch-v1.js` | Builds batches. It copies the format's shape, and leaves the rules about fields to the server. |
| `pending-changes.js` | Keeps the user's batch from page to page. This is the one pages import. |
| `review-changes.js` | The bar and dialog in `_CatalogAdmin.cshtml` that review, save and discard it |

- **Pages use the `_CatalogAdmin` layout**, which loads the pending changes before the page's own scripts.
- **`add` returns a key** that other new entries can refer to. Option links don't have one, so they are found by their
  product and option.
- **`discard` returns the entries that still refer to a new item**, and keeps the item if there are any.

- **`PreviewBatch` and `SubmitBatch` on `CatalogController`** describe the pending changes and save them. Both need
  `catalog.manage`.
- **Changes applied right away aren't stored**, so they have no undo. Scheduled ones do.
- **Times in the dialog are on the store's clock.**

## Applying and undoing

| Method on `ICatalogManager` | What it does |
|---|---|
| `CheckBatch(batch)` | Does everything `ApplyBatch` does, then rolls back. Use it for previews. |
| `ApplyBatch(batch)` | Applies the batch in one transaction and returns the batch that undoes it. |
| `GetBatchNames(batch)` | The names of the catalog items a batch mentions by ID, for showing it to people. |
| `UndoBatch(undo)` | Puts back what it can, and lists the rest in `Skipped`. |

`ValidationError` means the batch itself is wrong. `Conflict` means it doesn't match the catalog, and `Problems` lists
every reason found. Nothing is saved in either case.

- **The caller has to keep `Undo`**, unless the batch is stored (see below).
- **None of these check permissions.** The caller has to.
- **An undo skips single fields, not whole entries.** A price changed since the batch was applied stays, and the item's
  other fields go back.
- **An undo also changes items in the trash.** Otherwise one deleted during a sale would come back at the sale price.
- **Undoing an add archives it**, except option groups, which are deleted. An archived variant keeps its SKU.
- **An undo has its own rules** (it can archive in an update), so pass it to `UndoBatch`, not `ApplyBatch`.
- **Each product whose content changed gets one snapshot**, including products that use a changed option.

## Storing batches

`ICatalogBatchStore` keeps batches in the `CatalogBatches` table (`StoredCatalogBatch`). `CatalogService` implements it.

| Method | What it does |
|---|---|
| `ScheduleBatch(schedule)` | Checks a batch and stores it with its name, start, optional end and author |
| `ApplyStoredBatch(id)` | Applies it now, and stores its undo in the same transaction |
| `EndStoredBatch(id)` | Undoes it now |
| `CancelStoredBatch(id)` | Calls it off if it's waiting, or undoes it if it's applied |
| `GetDueBatches()` | What should have started or ended by now, in the order it was meant to happen |
| `GetStoredBatches(statuses)` / `GetStoredBatchContent(id)` | The list, and one batch's changes |

| Status | Meaning | Next |
|---|---|---|
| `Scheduled` | Waiting for its start | `Applied`, `Failed`, `Canceled` or `Missed` |
| `Applied` | Its changes are in the catalog | `Ended` |
| `Failed` | It didn't match the catalog, so nothing changed. The reasons are kept. | |
| `Ended` | It was undone. What the undo left alone is kept. | |
| `Canceled` | Called off before it was applied | |
| `Missed` | Its end passed before it could be applied, usually because the app was down | |

- **`CatalogBatchJob` runs whatever is due at the start of every minute.** It reads that from the database each time, so
  nothing is lost when the app was down. Overdue batches run in the order they were meant to happen, and ends go before
  starts at the same moment.
- **A database error makes later batches wait**, since they may only match once this one is done. After five tries in a
  row they stop waiting, and the batch keeps being tried.
- **A failed batch only shows in its status and the log.** Nobody is notified yet.
- **Each status can only be left once**, so a batch can't be applied twice.
- **A database error leaves the batch as it was**, so it can be tried again.
- **Scheduling refuses problems with adds, and only warns about the rest.** A price that doesn't match today may match by
  the time the batch starts.
- **Two batches that both end can't change the same variant's price at the same time.** Each undo would put back a price
  the other one set. A price change without an end isn't checked, so a sale running over it can fail or skip.
- **A stored batch can't be edited.** Cancel it and schedule a new one.

## Fields

| Type | `values` | `relations` |
|---|---|---|
| `product` | `Name`\*, `Description`, `Keywords`, `CoverMediaId`, `AlbumId`, `GroupId`, `IsArchived` | `GroupKey` |
| `variant` | `Name`\*, `Price`\*, `StrikePrice`, `Cost`, `Sku`, `Barcode`, `GroupId`, `IsArchived` | `ProductKey` (adds) |
| `option` | `Name`\*, `PriceDelta`, `GroupId`, `IsArchived` | `GroupKey` |
| `productOption` | `DefaultState`, `PriceDeltaOverride` | `ProductKey`, `OptionKey` (adds) |
| `category` | `Name`\*, `Description`, `ParentId`, `SortPriority`, `IsArchived` | `ParentKey` |
| `optionGroup` | `Name`\*, `Description`, `SortPriority`, `MaxSelections` | |

\* Required on an add.
