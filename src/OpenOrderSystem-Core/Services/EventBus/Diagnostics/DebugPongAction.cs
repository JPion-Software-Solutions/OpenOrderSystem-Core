using OpenOrderSystem.Core.Services.EventBus.Actions;
using OpenOrderSystem.Core.Services.EventBus.Actions.Interfaces;

namespace OpenOrderSystem.Core.Services.EventBus.Diagnostics;

/// <summary>
/// A test action that writes its <see cref="DebugPongSettings.Message"/> and the event that triggered it to the
/// log at Information level. Any event can trigger it, so a rule can point it at a real event to watch that event
/// flow through the bus.
/// </summary>
/// <remarks>
/// Logging is its whole effect, so running it twice for the same <see cref="RuleActionContext.ActionId"/> only
/// writes a second line, which is harmless.
/// </remarks>
[RuleAction("debug.pong", RuleActionKind.Service,
    DisplayName = "Debug Pong",
    Description = "Test action that writes a message and the triggering event to the log.",
    SettingsType = typeof(DebugPongSettings))]
public sealed class DebugPongAction(ILogger<DebugPongAction> logger) : IRuleActionHandler
{
    /// <inheritdoc />
    public Task<RuleActionResult> InvokeAsync(RuleActionContext context, CancellationToken ct)
    {
        if (!RuleActionSettings.TryReadSettings(context, out DebugPongSettings? settings, out var error))
            return Task.FromResult(RuleActionResult.Fail(error));

        var payload = context.Input.TryGetProperty(RuleActionSettings.EventKey, out var evt) ? evt.GetRawText() : "{}";

        logger.LogInformation(
            "PONG: {Message} (event {EventKey} {EventId}, rule {RuleId}, action {ActionId}, attempt {Attempt}) {Payload}",
            settings.Message, context.EventKey, context.EventId, context.RuleId, context.ActionId, context.Attempt, payload);

        return Task.FromResult(RuleActionResult.Ok());
    }
}

/// <summary>
/// Settings for <see cref="DebugPongAction"/>.
/// </summary>
/// <param name="Message">The text to log.</param>
public sealed record DebugPongSettings(string Message) : IValidatableSettings
{
    /// <inheritdoc />
    public IReadOnlyList<SettingsProblem> Validate() =>
        string.IsNullOrWhiteSpace(Message) ? [new("message", "Must not be blank.")] : [];
}
