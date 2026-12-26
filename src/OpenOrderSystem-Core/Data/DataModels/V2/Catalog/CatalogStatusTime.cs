using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

/// <summary>
/// Reads the "until" dates on <see cref="ICatalogEntry"/>: <see langword="null"/> means not set, a future date means
/// active, and a past date means expired, which is the same as not set.
/// </summary>
public static class CatalogStatusTime
{
    /// <summary>
    /// The "until" date of a status with no end. Not <see cref="DateTimeOffset.MaxValue"/>, because not every
    /// database stores that precisely enough to read the same value back.
    /// </summary>
    public static readonly DateTimeOffset Permanent = new(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);

    public static bool IsActive(DateTimeOffset? until, DateTimeOffset now) => until > now;

    public static bool IsHidden(this ICatalogEntry entry, DateTimeOffset now) => IsActive(entry.HiddenUntil, now);

    public static bool IsInternalOnly(this ICatalogEntry entry, DateTimeOffset now) => IsActive(entry.InternalUntil, now);

    public static bool IsOutOfStock(this ICatalogItem item, DateTimeOffset now) => IsActive(item.OutOfStockUntil, now);

    /// <summary>The date in UTC, no later than <see cref="Permanent"/>. Use on every date before storing it.</summary>
    public static DateTimeOffset? Normalize(DateTimeOffset? until) =>
        until is not { } date ? null : date >= Permanent ? Permanent : date.ToUniversalTime();

    // The methods above can't be translated to SQL, so queries use these.

    public static IQueryable<T> WhereNotHidden<T>(this IQueryable<T> query, DateTimeOffset now) where T : class, ICatalogEntry =>
        query.Where(e => e.HiddenUntil == null || e.HiddenUntil <= now);

    public static IQueryable<T> WhereNotInternalOnly<T>(this IQueryable<T> query, DateTimeOffset now) where T : class, ICatalogEntry =>
        query.Where(e => e.InternalUntil == null || e.InternalUntil <= now);
}
