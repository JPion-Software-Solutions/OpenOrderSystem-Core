// OpenOrderSystem.Core/Services/Ordering/Channels/OrderChannels.cs

namespace OpenOrderSystem.Core.Services.Ordering.Channels;

/// <summary>A way customers place orders, such as online ordering or a kiosk.</summary>
/// <param name="Key">
/// The channel's key: what an order's <c>OrderOrigin</c> holds and what schedules list. Lower case, never shown to
/// users.
/// </param>
/// <param name="Name">The name users see.</param>
public sealed record OrderChannel(string Key, string Name);

/// <summary>
/// The ordering channels everything agrees on: schedules offer these, and order placement should only be given these
/// keys. A stand-in until channels get their own configuration; until then the list is fixed in code
/// (<see cref="BuiltInOrderChannelCatalog"/>).
/// </summary>
public interface IOrderChannelCatalog
{
    /// <summary>Every channel, in the order to list them.</summary>
    IReadOnlyList<OrderChannel> Channels { get; }

    /// <summary>The channel with this key, compared ignoring case, or <c>null</c> when there's none.</summary>
    OrderChannel? Find(string key);
}

/// <summary>The channels core knows about until channels are configurable.</summary>
public sealed class BuiltInOrderChannelCatalog : IOrderChannelCatalog
{
    /// <summary>Online ordering on the store's website.</summary>
    public const string Web = "web";

    /// <summary>A self-service kiosk in the store.</summary>
    public const string Kiosk = "kiosk";

    /// <summary>Orders taken over the phone.</summary>
    public const string Phone = "phone";

    /// <summary>Orders taken at the counter.</summary>
    public const string InStore = "in-store";

    /// <summary>Orders from the legacy ordering API (the existing website integration).</summary>
    public const string Legacy = "legacy";

    /// <inheritdoc />
    public IReadOnlyList<OrderChannel> Channels { get; } =
    [
        new(Web, "Online ordering"),
        new(Kiosk, "Kiosk"),
        new(Phone, "Phone orders"),
        new(InStore, "In-store orders"),
        new(Legacy, "Legacy ordering API"),
    ];

    /// <inheritdoc />
    public OrderChannel? Find(string key) =>
        Channels.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));
}
