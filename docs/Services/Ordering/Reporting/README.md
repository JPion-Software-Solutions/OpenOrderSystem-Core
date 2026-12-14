# IOrderReportingService

`Services/Ordering/Reporting/`, implemented by `DatabaseOrderReportingService` (scoped).

Aggregates the orders placed in a period into a report. It only gathers figures. Formatting, sending and
scheduling reports are up to its callers, such as the ordering report job. Looking up individual orders belongs
to `IOrderQueryService`.

A report contains only the **sections** the caller asks for, and only the data those sections need is loaded. A
status-count report over a month never loads a line item.

## Building a report

Describe the report with an `OrderReportBob` (`Reporting/ReportBob/`), then pass it to `GetOrderReportAsync`:

```csharp
var today = await reporting.GetCurrentBusinessDayAsync();

var report = await reporting.GetOrderReportAsync(
    new OrderReportBob(ReportPeriod.Week(today.AddDays(-6)))
        .WithStatusCounts()
        .WithSales()
        .WithProducts(top: 5));

OrderStatusCounts status = report.Get(StatusSection.ReportKey);
IReadOnlyList<ProductSales> top = report.Get(ProductsSection.ReportKey);
```

| Builder call | Effect |
|---|---|
| `new OrderReportBob(period)` | Starts a report with no sections. |
| `.With…()` | Adds one section. Adding a section whose key is already there replaces it. |
| `.WithAllSections()` | Adds every registered section with its defaults. Sections added explicitly take the place of the defaults, in either order: `.WithAllSections().WithProducts(top: 5)` gives everything with the product list cut to five. |
| `.Add(section)` | Adds a section that has no `With…` method. |

A builder with no sections gives an empty report without touching the database.

### Periods

`ReportPeriod(FirstDay, LastDay)` covers business days, both included. An order belongs to the business day
encoded in its order number (see [OrderNumbers](../OrderNumbers/README.md)).

| Factory | Period |
|---|---|
| `ReportPeriod.Day(day)` | One day. |
| `ReportPeriod.Week(starting)` | Seven days: `starting` through `starting + 6`. |
| `ReportPeriod.Create(start, end)` | `start` through `end`. Same as the constructor. |

`GetOrderReportAsync` throws `ArgumentException` when `LastDay` is before `FirstDay`, and
`ArgumentOutOfRangeException` for a day outside the order number range.

### Reading a report

`OrderReport` has `Period`, `GeneratedAt` and `Data`, a read-only dictionary of each section's data keyed by
section key.

| Member | Use |
|---|---|
| `Get(SalesSection.ReportKey)` | Typed data. Throws `KeyNotFoundException` if the section wasn't asked for. |
| `TryGet(key, out value)` | For reports that may not have the section. |
| `Contains("sales")` | Checks by key name. |
| `Data` | For code that handles every section the same way, such as a serializer. |

## Built-in sections

Every order placed in the period has exactly one status. **Canceled** means flagged `IsCanceled`, or neither
queued nor in a stage (every order is placed into the queue, so one in neither has been taken out of the flow).
**Live** is everything else. **Sales** are the live orders not flagged waste or comp. Money is the sum of line
totals, options included, before order-level adjustments such as promotions.

| Key | Builder call | Data | Loads |
|---|---|---|---|
| `status` | `WithStatusCounts()` | `OrderStatusCounts`: placed, queued, in progress, fulfilled, canceled | Headers only |
| `sales` | `WithSales()` | `SalesFigures` for sales | Line items |
| `waste` | `WithWaste()` | `SalesFigures` for live orders flagged waste | Line items |
| `comp` | `WithComp()` | `SalesFigures` for live orders flagged comp | Line items |
| `canceled` | `WithCanceled()` | `SalesFigures` for canceled orders, at the value they would have had | Line items |
| `sales.by-origin` | `WithSalesByOrigin()` | `IReadOnlyList<OriginSales>`, largest subtotal first; origins grouped ignoring case | Line items |
| `sales.by-hour` | `WithSalesByHour()` | `SalesByHour`: `Hours` (`HourlySales` by store-local hour of **placement**, not pickup slot) across business hours, plus `OutOfHours` only when there are orders outside them. See below | Line items, time zone, schedule |
| `products` | `WithProducts(top)` | `IReadOnlyList<ProductSales>`, most items sold first, then revenue, then name; `top` keeps only the best sellers (default: all) | Line items |

`SalesFigures` is `Orders`, `Items` (the sum of line quantities), `Subtotal` and `AverageOrder` (rounded to the
cent, zero when there are no orders). Lines whose product has been deleted are grouped by name in `products`,
with `ProductId` null.

### Sales by hour

- **Business hours always come from the site schedule** (the one with no channels in `site:schedules`), whatever
  channel the order came from. Each business day in the period uses its own hours, overrides included.
- **`Hours`** lists every clock hour the site is open on any day of the period, including hours with no sales, in
  business-day order. With hours of 11:00 to 01:30 and a 02:00 end of day, that's 11 through 23, then 0 and 1.
- **In hours** means placed between that business day's exact open and close times. An order at 21:45 on a day
  closing at 21:30 is out of hours even though hour 21 is listed. The business day is the one in the order number.
- **`OutOfHours`** is `null` unless some orders fall outside business hours. A production site shouldn't have any;
  they come from a channel scheduled longer than the site, or from hours changed after the fact. With no site
  schedule, or on a closed day, every order is out of hours.

## How it works

1. The service collects the builder's sections, expanding `WithAllSections()` from the `IOrderReportSectionCatalog`.
2. It combines every section's `Needs` (`OrderReportNeeds.LineItems`, `LocalTimeZone`, `Schedule`).
3. It loads the period's orders by order number range (indexed), with line items only if needed, and the queue
   state, filtered on the same range.
4. Each section builds its data from the shared `OrderReportContext`.

`OrderReportContext` holds the orders and the shared logic: `Canceled`, `Live`, `Sales`, `IsQueued`, `IsCanceled`,
`LinesOf`, `Subtotal`, `Figures`, `LocalTimeZone`, `SiteSchedule` and `EndOfDay`. Reading line items, the time zone
or the schedule when no section declared them throws `InvalidOperationException`, so a section with a missing `Needs` flag fails loudly instead of
reporting zeros.

Orders are worked out in memory. A business day holds at most 999 orders, so a month is about 30,000 headers,
plus their lines when a section needs them.

## Adding a section

Add one file to `Services/Ordering/Reporting/ReportBob/` (or to a plugin assembly) holding the section and its
builder extension. Nothing else changes: neither the builder, the report, nor the service.

```csharp
[ReportSection(KeyName)]
public sealed class AverageItemsSection : OrderReportSection<decimal>
{
    public const string KeyName = "sales.average-items";
    public static readonly ReportKey<decimal> ReportKey = new(KeyName);

    public AverageItemsSection() : base(ReportKey) { }

    public override OrderReportNeeds Needs => OrderReportNeeds.LineItems;

    public override decimal Build(OrderReportContext context)
    {
        var figures = context.Figures(context.Sales);
        return figures.Orders == 0 ? 0m : (decimal)figures.Items / figures.Orders;
    }
}

public static class AverageItemsSectionBobExtensions
{
    public static OrderReportBob WithAverageItems(this OrderReportBob bob) => bob.Add(new AverageItemsSection());
}
```

Rules:

- **Key:** unique, lowercase, dot-separated. Put it in a `KeyName` const, used by both the attribute and the
  `ReportKey`.
- **Parameterless constructor:** required. `WithAllSections()` uses the instance it creates, so it should give
  the section's everyday defaults. Options such as `top` go in other constructors and the `With…` method.
- **Immutable:** the catalog's instance is shared by every report.
- **`Needs`:** declare everything the section reads beyond headers and queue state.
- **Never return null:** an empty period gives zeros or empty lists.

`AddOosOrderingServices` scans for `[ReportSection]` classes through `AttributedTypeScanner`, the same way rule
actions and system events are found, and registers the singleton `IOrderReportSectionCatalog`. Only this
assembly and assemblies that reference it are scanned, and only those already loaded. Startup fails with every
problem listed if a key is blank or duplicated, the class doesn't implement `IOrderReportSection`, is an open
generic type, has no public parameterless constructor or throws from it, or its `Key` differs from its attribute.

A section without the attribute still works through `.Add(section)`, but `WithAllSections()` won't include it.
