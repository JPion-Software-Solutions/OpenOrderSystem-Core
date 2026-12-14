using System.Reflection;
using System.Text.Json;
using OpenOrderSystem.Core.Services.EmailService.Actions;
using OpenOrderSystem.Core.Services.EventBus.Actions;
using static OpenOrderSystem.Core.Tests.Services.EmailService.Actions.EmailActionTestSupport;

namespace OpenOrderSystem.Core.Tests.Services.EmailService.Actions;

/// <summary>
/// <see cref="EmailOrderAction"/> accepts realistic order email settings and events, keeps the event's
/// template data intact, and rejects bad settings as permanent failures.
/// </summary>
public class EmailOrderActionTests
{
    private const string Key = "email.order";

    /// <summary>Confirmation sent when an order is placed: line items with nested modifiers and totals.</summary>
    private const string OrderReceivedSettings = """{ "templateName": "order.received" }""";

    private const string OrderReceived = """
        {
          "customerEmail": "pat.customer@example.com",
          "orderData": {
            "orderNumber": "A-1077",
            "confirmationNumber": "VM7Q-K2P",
            "customerName": "Pat",
            "placedAt": "2026-11-10T17:42:00-05:00",
            "origin": "online",
            "pickupEstimate": "2026-11-10T18:05:00-05:00",
            "lines": [
              {
                "name": "Pepperoni 14\"",
                "quantity": 1,
                "unitPrice": 18.00,
                "modifiers": [
                  { "name": "Extra cheese", "price": 2.00 },
                  { "name": "Well done", "price": 0.00 }
                ]
              },
              { "name": "Garlic Knots", "quantity": 2, "unitPrice": 6.00, "modifiers": [] }
            ],
            "subtotal": 32.00,
            "tax": 2.24,
            "total": 34.24,
            "paid": true,
            "specialInstructions": "Please cut into squares"
          }
        }
        """;

    /// <summary>Notice sent when an order reaches the ready stage: pickup details and a null note.</summary>
    private const string OrderReadyForPickupSettings = """{ "templateName": "order.ready-for-pickup" }""";

    private const string OrderReadyForPickup = """
        {
          "customerEmail": "pat.customer@example.com",
          "orderData": {
            "orderNumber": "A-1077",
            "customerName": "Pat",
            "readyAt": "2026-11-10T18:01:30-05:00",
            "pickupLocation": "Front counter, left window",
            "holdMinutes": 30,
            "balanceDue": 0.00,
            "itemCount": 3,
            "staffNote": null
          }
        }
        """;

    public static TheoryData<string, string, string> Scenarios => new()
    {
        { nameof(OrderReceived), OrderReceivedSettings, OrderReceived },
        { nameof(OrderReadyForPickup), OrderReadyForPickupSettings, OrderReadyForPickup },
    };

    /// <summary>The order event as a handler will read it once event types exist.</summary>
    private sealed record OrderEvent(string CustomerEmail, Dictionary<string, JsonElement> OrderData);

    private static OrderEvent ReadEvent(string settingsJson, string eventJson)
    {
        Assert.True(RuleActionSettings.TryReadEvent(Context(Key, settingsJson, eventJson), out OrderEvent? value, out var error), error);
        return value;
    }

    private static EmailOrderSettings ReadSettings(string settingsJson)
    {
        Assert.True(RuleActionSettings.TryReadSettings(Context(Key, settingsJson), out EmailOrderSettings? value, out var error), error);
        return value;
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task Invoke_ValidOrderEmail_Succeeds(string scenario, string settingsJson, string eventJson)
    {
        var result = await new EmailOrderAction().InvokeAsync(Context(Key, settingsJson, eventJson), CancellationToken.None);

        Assert.True(result.Status == RuleActionStatus.Success, $"{scenario}: {result.ErrorMessage}");
        Assert.Null(result.JobId); // service actions never produce device jobs
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Event_ValidOrderEmail_PreservesEveryDataValue(string scenario, string settingsJson, string eventJson)
    {
        _ = scenario;
        AssertDataPreserved(eventJson, "orderData", ReadEvent(settingsJson, eventJson).OrderData);
    }

    [Fact]
    public void Input_OrderReceived_KeepsSettingsAndEventApart()
    {
        Assert.Equal("order.received", ReadSettings(OrderReceivedSettings).TemplateName);

        var p = ReadEvent(OrderReceivedSettings, OrderReceived);
        Assert.Equal("pat.customer@example.com", p.CustomerEmail);

        var lines = p.OrderData["lines"];
        Assert.Equal(2, lines.GetArrayLength());
        Assert.Equal(2, lines[0].GetProperty("modifiers").GetArrayLength());
        Assert.Equal(0, lines[1].GetProperty("modifiers").GetArrayLength());
        Assert.Equal(34.24m, p.OrderData["total"].GetDecimal());
        Assert.Equal(JsonValueKind.True, p.OrderData["paid"].ValueKind);
    }

    [Fact]
    public void Event_OrderReadyForPickup_KeepsPickupDetailsAndNullNote()
    {
        var p = ReadEvent(OrderReadyForPickupSettings, OrderReadyForPickup);
        Assert.Equal("Front counter, left window", p.OrderData["pickupLocation"].GetString());
        Assert.Equal(30, p.OrderData["holdMinutes"].GetInt32());
        Assert.Equal(0m, p.OrderData["balanceDue"].GetDecimal());
        Assert.Equal(JsonValueKind.Null, p.OrderData["staffNote"].ValueKind);
    }

    [Theory]
    [InlineData("missing settings", null)]
    [InlineData("missing templateName", """{ }""")]
    [InlineData("null templateName", """{ "templateName": null }""")]
    [InlineData("blank templateName", """{ "templateName": "" }""")]
    [InlineData("settings not an object", "\"order.received\"")]
    public async Task Invoke_InvalidSettings_FailsPermanently(string problem, string? settingsJson)
    {
        var result = await new EmailOrderAction().InvokeAsync(Context(Key, settingsJson, OrderReceived), CancellationToken.None);

        Assert.True(result.Status == RuleActionStatus.PermanentFailure, $"{problem}: got {result.Status}");
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage), problem);
    }

    [Fact]
    public async Task Invoke_Retry_SameInputStillSucceeds()
    {
        // At-least-once delivery: a later attempt with the same input must behave the same.
        var action = new EmailOrderAction();
        var first = Context(Key, OrderReadyForPickupSettings, OrderReadyForPickup);
        var retry = first with { Attempt = 2 };

        Assert.Equal(RuleActionStatus.Success, (await action.InvokeAsync(first, CancellationToken.None)).Status);
        Assert.Equal(RuleActionStatus.Success, (await action.InvokeAsync(retry, CancellationToken.None)).Status);
    }

    [Fact]
    public void Attribute_DeclaresServiceActionWithoutDeviceType()
    {
        var attribute = typeof(EmailOrderAction).GetCustomAttribute<RuleActionAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(Key, attribute.Key);
        Assert.Equal(RuleActionKind.Service, attribute.Kind);
        Assert.Null(attribute.TargetDeviceType);
        Assert.Equal(typeof(EmailOrderSettings), attribute.SettingsType);
    }
}
