namespace OpenOrderSystem.Core.Services.EventBus;

/// <summary>
/// Configuration store keys and defaults used by the event bus.
/// </summary>
public static class EventBusConfigKeys
{
    /// <summary>
    /// Days to keep processed outbox events and succeeded rule actions before the retention job deletes them,
    /// counted from when they finished. Zero or less keeps them forever.
    /// </summary>
    public const string RetentionDays = "oos:eventbus.retentionDays";

    /// <summary>The default for <see cref="RetentionDays"/>.</summary>
    public const int DefaultRetentionDays = 30;

    /// <summary>
    /// Days to keep dead-lettered (failed) rule actions before the retention job deletes them, counted from when
    /// they failed for good. Longer than <see cref="RetentionDays"/> by default, to leave time to look into them.
    /// Zero or less keeps them forever.
    /// </summary>
    public const string DeadLetterRetentionDays = "oos:eventbus.deadLetterRetentionDays";

    /// <summary>The default for <see cref="DeadLetterRetentionDays"/>.</summary>
    public const int DefaultDeadLetterRetentionDays = 90;
}
