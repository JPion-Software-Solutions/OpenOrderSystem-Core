using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.EventBus;
using OpenOrderSystem.Core.Services.EventBus.EventRules.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Events.Interfaces;
using OpenOrderSystem.Core.Services.QuartzScheduler.Jobs;

namespace OpenOrderSystem.Core.Services.EventBus.Diagnostics;

/// <summary>
/// The "Event Bus Ping" post-boot task: a ping-pong check that the event bus works end to end.
/// </summary>
/// <remarks>
/// <para>
/// Queued by the boot mode in Development only. After boot it makes sure the ping rule exists, then raises
/// <see cref="DebugPing"/>. The dispatcher matches the rule and queues <see cref="DebugPongAction"/>, and the worker
/// runs it, which logs a line starting <c>PONG:</c>. Seeing that line means raising, the wake, dispatch, the queue
/// and the worker all work.
/// </para>
/// <para>
/// The rule is created only when no rule for <c>debug.ping</c> exists, so it can be edited, disabled or deleted
/// like any other; a deleted one comes back on the next boot. To stop the ping for good, disable the rule.
/// </para>
/// </remarks>
public static class BootPingTask
{
    /// <summary>The name the task is queued and logged under.</summary>
    public const string Name = "Event Bus Ping";

    /// <summary>
    /// The rule created when none exists: every <c>debug.ping</c> runs <c>debug.pong</c>.
    /// </summary>
    internal const string RuleBody = """
        {
          "trigger": { "all": [ { "field": "bootedAt", "op": "exists" } ] },
          "actions": [ { "action": "debug.pong", "settings": { "message": "pong" } } ]
        }
        """;

    /// <summary>
    /// Ensures the ping rule exists, then raises <see cref="DebugPing"/>.
    /// </summary>
    /// <param name="services">The task's scoped service provider.</param>
    /// <returns>
    /// Unsuccessful, so the runner retries, if the created rule is not valid. That only happens if
    /// <c>debug.pong</c> or <c>debug.ping</c> stopped being registered.
    /// </returns>
    public static async Task<PostBootTaskResult> RunAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<OosDbContext>();
        var bus = services.GetRequiredService<ISystemEventBus>();
        var validation = services.GetRequiredService<IEventRuleValidationService>();
        var time = services.GetService<TimeProvider>() ?? TimeProvider.System;

        var created = false;
        if (!await db.EventRules.AnyAsync(r => r.EventKey == "debug.ping"))
        {
            var rule = new EventRule
            {
                EventKey = "debug.ping",
                Description = "Dev ping-pong: logs \"PONG: pong\" after every boot in Development. Created at boot when no debug.ping rule exists; disable it to stop the ping.",
                Rules = RuleBody,
            };

            var errors = await validation.ValidateAsync(rule);
            if (errors.Count > 0)
                return new PostBootTaskResult(false, Name,
                    $"The ping rule is not valid: {string.Join("; ", errors.Select(e => e.ToString()))}");

            db.EventRules.Add(rule);
            created = true;
        }

        var id = bus.Raise(db, new DebugPing(time.GetUtcNow(), Environment.MachineName));
        await db.SaveChangesAsync();

        return new PostBootTaskResult(true, Name,
            $"Raised debug.ping {id}{(created ? " and created the ping rule" : "")}. Watch the log for \"PONG:\".");
    }
}
