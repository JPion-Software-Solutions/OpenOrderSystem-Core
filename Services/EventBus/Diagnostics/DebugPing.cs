using OpenOrderSystem.Core.Services.EventBus.Events;
using OpenOrderSystem.Core.Services.EventBus.Events.Interfaces;

namespace OpenOrderSystem.Core.Services.EventBus.Diagnostics;

/// <summary>
/// A test event for checking the event bus end to end. Raised once per boot in Development by
/// <see cref="BootPingTask"/>; nothing else raises it.
/// </summary>
/// <param name="BootedAt">When the app finished booting and raised the ping (UTC).</param>
/// <param name="MachineName">The machine that booted, so a log line shows where the ping came from.</param>
[SystemEvent("debug.ping",
    DisplayName = "Debug Ping",
    Description = "Test event raised after boot in Development, to check the event bus end to end.")]
public sealed record DebugPing(DateTimeOffset BootedAt, string MachineName) : ISystemEvent;
