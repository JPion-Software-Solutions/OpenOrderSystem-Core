using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenOrderSystem.Core.API.V2.System;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Interfaces;

namespace OpenOrderSystem.Core.Services.Ordering.Timekeeping;

/// <summary>
/// Default singleton implementation of <see cref="ITimekeepingService"/>.
/// </summary>
public class TimekeepingService : ITimekeepingService
{
    private sealed record HoldEntry(SlotHold Hold, TimeSpan Duration, bool IsClaimed);

    private readonly ConcurrentDictionary<Guid, HoldEntry> _holds = new();
    // Serializes hold placement so two carts can't both take the last space in a slot.
    private readonly SemaphoreSlim _holdGate = new(1, 1);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IDbContextFactory<OosDbContext> _contextFactory;
    private readonly ILogger<TimekeepingService> _logger;
    private readonly TimeProvider _time;

    /// <summary>
    /// Initializes a new instance of <see cref="TimekeepingService"/>.
    /// </summary>
    /// <remarks>
    /// The config store is scoped, so it is resolved from a short-lived scope rather than captured.
    /// </remarks>
    /// <param name="scopeFactory">Creates the short-lived scopes the config store is read from.</param>
    /// <param name="contextFactory">Creates contexts for counting placed orders.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="timeProvider">The clock; defaults to <see cref="TimeProvider.System"/>. Tests pass a fake one.</param>
    public TimekeepingService(
        IServiceScopeFactory scopeFactory,
        IDbContextFactory<OosDbContext> contextFactory,
        ILogger<TimekeepingService> logger,
        TimeProvider? timeProvider = null)
    {
        _scopeFactory = scopeFactory;
        _contextFactory = contextFactory;
        _logger = logger;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async Task<bool> IsAcceptingOrdersAsync(string? channel = null)
        => IsAcceptingOrders(await LoadSettingsAsync(), _time.GetUtcNow(), channel);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ChannelOrderingStatus>> GetChannelStatusesAsync()
    {
        var settings = await LoadSettingsAsync();
        var now = _time.GetUtcNow();
        var businessDay = settings.BusinessDayOf(now);

        var channels = new List<string?> { null };
        channels.AddRange(settings.Schedules.Schedules
            .SelectMany(s => s.Channels ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase));

        return channels.Select(channel =>
        {
            var window = settings.WindowFor(businessDay, channel);
            return new ChannelOrderingStatus(
                channel,
                settings.Schedules.Resolve(channel)?.Name,
                window is { } w ? settings.BusinessToInstant(businessDay, w.Open) : null,
                window is { } c ? settings.BusinessToInstant(businessDay, c.Close) : null,
                IsAcceptingOrders(settings, now, channel));
        }).ToList();
    }

    /// <summary>
    /// Adds <c>Accepting_Orders</c> to the ping response: each channel's hours today and whether it is taking
    /// orders, from <see cref="GetChannelStatusesAsync"/>. The site schedule is listed as <c>*</c>.
    /// </summary>
    /// <remarks>
    /// Ping data has to be registered before <see cref="PingUtility.Lock"/>, which runs once the app is built and
    /// before this singleton is first created, so the ordering builder extension calls this while registering
    /// the service. The service is resolved from each ping request.
    /// </remarks>
    internal static void RegisterPing() =>
        PingUtility.RegisterData("Accepting_Orders", async services =>
        {
            if (services.GetService<ITimekeepingService>() is not { } timekeeping)
                return "unavailable";

            return (await timekeeping.GetChannelStatusesAsync()).ToDictionary(
                s => s.Channel ?? "*",
                s => (object)new { s.Schedule, s.Opens, s.Closes, s.IsAcceptingOrders });
        });

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SlotAvailability>> GetSlotsAsync(DateOnly businessDay, string? channel = null)
        => await BuildSlotsAsync(await LoadSettingsAsync(), businessDay, _time.GetUtcNow(), excludeCartId: null, channel);

    /// <inheritdoc/>
    public async Task<SlotHoldResult> HoldSlotAsync(Guid cartId, DateTimeOffset? requested, string? channel = null)
    {
        var settings = await LoadSettingsAsync();
        var now = _time.GetUtcNow();

        if (!IsAcceptingOrders(settings, now, channel))
            return new SlotHoldResult(SlotHoldStatus.NotAcceptingOrders, Message: "We aren't accepting orders right now.");

        await _holdGate.WaitAsync();
        try
        {
            // The cart's existing hold is excluded so it doesn't count against the slot it's replacing.
            var slots = await BuildSlotsAsync(settings, settings.BusinessDayOf(now), now, excludeCartId: cartId, channel);

            SlotAvailability? slot;
            if (requested is null)
            {
                slot = slots.FirstOrDefault(s => s.IsSelectable);
                if (slot is null)
                    return new SlotHoldResult(SlotHoldStatus.Unavailable, Message: "There are no pickup times left today.");
            }
            else
            {
                slot = slots.FirstOrDefault(s => s.Slot == requested.Value.ToUniversalTime());
                if (slot is null || slot.Slot - now < settings.LeadTime)
                    return new SlotHoldResult(SlotHoldStatus.InvalidSlot, Message: "That pickup time isn't available.");
                if (slot.Remaining <= 0)
                    return new SlotHoldResult(SlotHoldStatus.Unavailable, Message: "That pickup time is full.");
            }

            var hold = new SlotHold(cartId, slot.Slot, now.AddMinutes(settings.HoldMinutes));
            _holds[cartId] = new HoldEntry(hold, hold.ExpiresAt - now, IsClaimed: false);
            _logger.LogDebug("Cart '{CartId}' holds slot {Slot} until {ExpiresAt}.", cartId, hold.Slot, hold.ExpiresAt);
            return new SlotHoldResult(SlotHoldStatus.Held, hold);
        }
        finally
        {
            _holdGate.Release();
        }
    }

    /// <inheritdoc/>
    public SlotHold? GetHold(Guid cartId)
        => _holds.TryGetValue(cartId, out var entry) && IsLive(entry, _time.GetUtcNow()) ? entry.Hold : null;

    /// <inheritdoc/>
    public SlotHold? ClaimHold(Guid cartId)
    {
        if (!_holds.TryGetValue(cartId, out var entry) || entry.IsClaimed || !IsLive(entry, _time.GetUtcNow()))
            return null;
        // Compare-and-swap: only one caller can move this exact entry to claimed.
        return _holds.TryUpdate(cartId, entry with { IsClaimed = true }, entry) ? entry.Hold : null;
    }

    /// <inheritdoc/>
    public void CompleteHold(Guid cartId) => _holds.TryRemove(cartId, out _);

    /// <inheritdoc/>
    public void UnclaimHold(Guid cartId)
    {
        if (_holds.TryGetValue(cartId, out var entry) && entry.IsClaimed)
        {
            var renewed = entry.Hold with { ExpiresAt = _time.GetUtcNow() + entry.Duration };
            _holds.TryUpdate(cartId, entry with { Hold = renewed, IsClaimed = false }, entry);
        }
    }

    /// <inheritdoc/>
    public void ReleaseHold(Guid cartId) => _holds.TryRemove(cartId, out _);

    /// <inheritdoc/>
    public async Task<TimeSpan> GetLeadTimeAsync() => (await LoadSettingsAsync()).LeadTime;

    private async Task<OrderingSettings> LoadSettingsAsync()
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        return await OrderingSettings.LoadAsync(
            scope.ServiceProvider.GetRequiredService<IConfigurationStore>(),
            scope.ServiceProvider.GetRequiredService<ITimeNormalizationService>());
    }

    private bool IsAcceptingOrders(OrderingSettings settings, DateTimeOffset now, string? channel)
    {
        if (!settings.AcceptingOrders || !IsStaffTerminalOnline())
            return false;

        // Compared by business day, so hours that run past midnight still count as the day they started on.
        var window = settings.WindowFor(settings.BusinessDayOf(now), channel);
        var time = settings.BusinessTimeOf(now);
        return window is { } w && time >= w.Open && time < w.Close;
    }

    /// <summary>
    /// Stub until the device communication service can report whether a staff terminal is online.
    /// </summary>
    private static bool IsStaffTerminalOnline() => true;

    private async Task<IReadOnlyList<SlotAvailability>> BuildSlotsAsync(
        OrderingSettings settings, DateOnly businessDay, DateTimeOffset now, Guid? excludeCartId, string? channel)
    {
        if (settings.WindowFor(businessDay, channel) is not { } window || settings.SlotPeriodMinutes <= 0)
            return [];

        var period = TimeSpan.FromMinutes(settings.SlotPeriodMinutes);
        var starts = new List<DateTimeOffset>();
        for (var t = window.Open; t < window.Close; t += period)
        {
            if (settings.BusinessToInstant(businessDay, t) is { } instant)
                starts.Add(instant);
        }
        if (starts.Count == 0)
            return [];

        var placed = await CountPlacedOrdersAsync(starts[0], starts[^1]);
        var held = _holds.Values
            .Where(e => IsLive(e, now) && e.Hold.CartId != excludeCartId)
            .GroupBy(e => e.Hold.Slot)
            .ToDictionary(g => g.Key, g => g.Count());

        return starts.Select(slot =>
        {
            var remaining = settings.SlotsPerPeriod - placed.GetValueOrDefault(slot) - held.GetValueOrDefault(slot);
            return new SlotAvailability(slot, settings.SlotsPerPeriod, Math.Max(remaining, 0),
                IsSelectable: remaining > 0 && slot - now >= settings.LeadTime);
        }).ToList();
    }

    private async Task<Dictionary<DateTimeOffset, int>> CountPlacedOrdersAsync(DateTimeOffset first, DateTimeOffset last)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var orders = await db.Orders
            .AsNoTracking()
            .Where(o => o.AssignedTimeSlot >= first && o.AssignedTimeSlot <= last)
            .Select(o => new { o.AssignedTimeSlot, o.Flags })
            .ToListAsync();

        return orders
            .Where(o => !o.Flags.HasFlag(OrderHeaderFlags.IsCanceled))
            .GroupBy(o => o.AssignedTimeSlot.ToUniversalTime())
            .ToDictionary(g => g.Key, g => g.Count());
    }

    private static bool IsLive(HoldEntry entry, DateTimeOffset now) => entry.IsClaimed || entry.Hold.ExpiresAt > now;
}
