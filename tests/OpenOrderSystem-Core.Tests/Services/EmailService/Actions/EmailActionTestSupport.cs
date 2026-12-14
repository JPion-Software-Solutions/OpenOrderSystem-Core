using System.Text.Json;
using OpenOrderSystem.Core.Services.EventBus;
using OpenOrderSystem.Core.Services.EventBus.Actions;

namespace OpenOrderSystem.Core.Tests.Services.EmailService.Actions;

/// <summary>Builds action contexts and checks template data for the email action tests.</summary>
internal static class EmailActionTestSupport
{
    /// <summary>
    /// A context as the action worker would build it for a service action: the input holds the event and
    /// the rule's settings under separate keys, and there is no target device.
    /// </summary>
    /// <param name="settingsJson">The rule's settings, or <see langword="null"/> to omit the key.</param>
    /// <param name="eventJson">The event payload, or <see langword="null"/> to omit the key.</param>
    public static RuleActionContext Context(string actionKey, string? settingsJson, string? eventJson = "{}", int attempt = 1)
    {
        var parts = new List<string>();
        if (eventJson is not null) parts.Add($"\"event\": {eventJson}");
        if (settingsJson is not null) parts.Add($"\"settings\": {settingsJson}");

        using var doc = JsonDocument.Parse($"{{ {string.Join(", ", parts)} }}");
        return new RuleActionContext
        {
            ActionId = Guid.NewGuid(),
            Attempt = attempt,
            EventId = Guid.NewGuid(),
            EventKey = "test.event",
            RuleId = Guid.NewGuid(),
            ActionKey = actionKey,
            TargetDeviceId = null,
            Input = doc.RootElement.Clone(),
        };
    }

    /// <summary>
    /// Asserts that the template data read from the event holds exactly the keys and values in the source
    /// JSON, compared structurally, so nothing is dropped, renamed or reshaped on the way to the renderer.
    /// </summary>
    public static void AssertDataPreserved(string eventJson, string dataProperty, IReadOnlyDictionary<string, JsonElement> data)
    {
        using var doc = JsonDocument.Parse(eventJson);
        var expected = doc.RootElement.GetProperty(dataProperty);

        Assert.Equal(expected.EnumerateObject().Select(p => p.Name).Order(), data.Keys.Order());
        foreach (var property in expected.EnumerateObject())
            Assert.True(JsonElement.DeepEquals(property.Value, data[property.Name]),
                $"{dataProperty}.{property.Name} changed: expected {property.Value.GetRawText()}, got {data[property.Name].GetRawText()}");
    }
}
