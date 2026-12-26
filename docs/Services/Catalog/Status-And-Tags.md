# Status, Tags and Metadata

Three ways to attach something to a catalog item (a product, variant or option). Which one to use:

| Use | For | Example |
|---|---|---|
| **Status** | Whether it can be seen or ordered. Core checks these on every read and every cart. | Hidden, out of stock |
| **Tag** | Telling some code to do something with the item. That code owns the tag, and declares it. | Highlight it, offer a drink with it |
| **Metadata** | Information about the item. Any key works, and nothing in the system changes its behavior because of it. | Calories, allergens, spice level |

If removing it would change what the system does, it's a tag. If the item would only be described less fully, it's metadata.

## Status

| Status | Public ordering (web, kiosk) | Staff ordering | Admin area |
|---|---|---|---|
| None | Shown | Shown | Shown |
| `InternalOnly` | Not shown | Shown | Shown, marked internal |
| `Hidden` | Not shown | Not shown | In the hidden list |
| `OutOfStock` | Can't be ordered | Can't be ordered | Shown |
| Archived | Not shown | Not shown | In the trash |

- **Statuses are "until" dates**: `HiddenUntilUtc`, `InternalUntilUtc` and `OutOfStockUntilUtc`. Null means not set, a future date
  means active, and a past date means expired. They end by themselves; no job runs, and nothing is raised when one does,
  so a menu that's already open doesn't change until it reloads.
- **Dates are converted to UTC when they're saved**, never when they're read. Anything that sets one of these columns
  directly has to store UTC.
- **`ICatalogEntry.Permanent`** (9999-12-31 UTC) means "until someone changes it". In a DTO, check `IsPermanent`
  instead of showing the date.
- **`ArchivedUtc` is different:** it's when the item was archived, not when that ends.
- **They're independent.** An internal item that's hidden and then shown again is still internal.
- **When `InternalOnly` ends, the item becomes public.** Screens that set an end date should say so.
- **Categories** can be hidden, internal only or archived. The first two apply to everything in the category, at any
  depth. A category can't be out of stock and has no tags.
- **Restoring an archived item brings it back hidden**, so an old price doesn't go straight onto the menu.

In C#, use `IsHidden`, `IsInternal`, `IsOutOfStock` and `IsArchived` on `ICatalogEntry` / `ICatalogItem`. They compare with the
current UTC time. They're interface members, so a `Product` variable has to be used as an `ICatalogItem` to reach them, and
they can't run in a database query; there, compare the date columns with `DateTimeOffset.UtcNow`.

## Tags

A tag is declared on a `const string` in a class implementing `ICatalogTagSet`. A startup scan finds them, plugins'
included, the same way it finds permissions:

```csharp
public sealed class LoyaltyTags : ICatalogTagSet
{
    [CatalogTag("Points multiplier", "Multiplies the loyalty points this item earns.",
        AppliesTo = CatalogItemType.Product, ValueType = CatalogTagValueType.Number, ValueRequired = true)]
    public const string Multiplier = "loyalty.points_multiplier";
}

await catalog.SetTag(CatalogItemType.Product, id, new(LoyaltyTags.Multiplier, JsonSerializer.SerializeToElement(2)));
```

A tag takes no value unless it's declared with a `ValueType`:

| Type | Value |
|---|---|
| `None` | None allowed |
| `Text` | A string that isn't blank |
| `Number` | A number |
| `Items` | A list of catalog items: `[{ "type": "variant", "id": "…" }]`. Build it with `CatalogTagValues.FromItems`, read it with `ToItems` |

- **Listed items** have to exist when the tag is set. Reads leave out the ones that read couldn't return itself (hidden,
  internal or archived), and leave out a tag that needs a list once nothing in it is left. The list is JSON, so the
  database can't enforce it or search it well: something that needs prices per item, or lookups from the other side,
  should have its own table.
- **A tag that's no longer declared** stays in the database and is ignored, so removing a plugin and adding it back loses
  nothing. `RemoveTag` works on it.
- **Core's tags** are in `CoreCatalogTags`: `core.highlighted`, `core.on_special` and `core.promoted_offer`.

Tags are stored in `ProductTags`, `VariantTags` and `OptionTags`, and EF loads them with their item automatically.
Neither statuses nor tags are written to [snapshots](Product-Snapshots.md).
