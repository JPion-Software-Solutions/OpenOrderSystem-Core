using OpenOrderSystem.Core.Services.Config.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.OrderNumbers;

/// <summary>
/// The parts of a plain order number, <c>xxxxxyyy</c>, that don't depend on the site: <c>yyy</c> is the order
/// sequence within its business day. The day part, <c>xxxxx</c>, is read with <see cref="OrderNumbering"/>.
/// </summary>
public static class OrderNumber
{
    public const int MaxSequence = 999;

    /// <summary>The within-day sequence encoded in an order number.</summary>
    public static int SequenceOf(int orderNumber) => orderNumber % 1000;
}

/// <summary>
/// Composes and decomposes plain order numbers in the form <c>xxxxxyyy</c>: <c>xxxxx</c> is the number of
/// business days since <see cref="BusinessDayZero"/>, <c>yyy</c> the order sequence within that day.
/// </summary>
/// <remarks>
/// Business day zero is the site's first business day, stored under <see cref="OrderingConfigKeys.BusinessDayZero"/>.
/// It must never change once an order exists: every stored number would then mean a different day.
/// </remarks>
/// <param name="BusinessDayZero">Business day zero, the site's first business day.</param>
public sealed record OrderNumbering(DateOnly BusinessDayZero)
{
    private const int MaxDayIndex = 99_999;

    /// <summary>
    /// Reads business day zero from the config store, falling back to
    /// <see cref="OrderingConfigKeys.DefaultBusinessDayZero"/> when it isn't set.
    /// </summary>
    public static async Task<OrderNumbering> LoadAsync(IConfigurationStore config) =>
        new(await config.GetConfigurationAsync(OrderingConfigKeys.BusinessDayZero, OrderingConfigKeys.DefaultBusinessDayZero));

    /// <summary>The lowest and highest order numbers available on a business day.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The day is before business day zero, or too far after it.</exception>
    public (int First, int Last) RangeFor(DateOnly businessDay)
    {
        var dayIndex = businessDay.DayNumber - BusinessDayZero.DayNumber;
        if (dayIndex is < 0 or > MaxDayIndex)
            throw new ArgumentOutOfRangeException(nameof(businessDay), businessDay,
                $"Business day is outside the order number range: it must be from {BusinessDayZero:yyyy-MM-dd} to {BusinessDayZero.AddDays(MaxDayIndex):yyyy-MM-dd}.");
        return (dayIndex * 1000 + 1, dayIndex * 1000 + OrderNumber.MaxSequence);
    }

    /// <summary>The business day encoded in an order number.</summary>
    public DateOnly BusinessDayOf(int orderNumber) => BusinessDayZero.AddDays(orderNumber / 1000);
}
