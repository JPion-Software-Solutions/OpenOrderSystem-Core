using System.Reflection;
using System.Text.Json;
using OpenOrderSystem.Core.Services.EmailService.Actions;
using OpenOrderSystem.Core.Services.EventBus.Actions;
using static OpenOrderSystem.Core.Tests.Services.EmailService.Actions.EmailActionTestSupport;

namespace OpenOrderSystem.Core.Tests.Services.EmailService.Actions;

/// <summary>
/// <see cref="EmailReportAction"/> accepts realistic report settings and events of very different shapes,
/// keeps the event's template data intact, and rejects bad settings as permanent failures.
/// </summary>
public class EmailReportActionTests
{
    private const string Key = "email.report";

    /// <summary>Closing summary for one business day: flat totals, a breakdown list, and a negative amount.</summary>
    private const string EndOfDaySettings = """{ "templateName": "report.end-of-day", "recipients": ["manager@example.com", "owner@example.com"] }""";

    private const string EndOfDay = """
        {
          "reportData": {
            "storeName": "Village Market",
            "businessDate": "2026-11-09",
            "orderCount": 87,
            "grossSales": 1842.75,
            "discounts": 36.10,
            "tax": 129.00,
            "tips": 212.40,
            "payments": [
              { "method": "card", "count": 64, "amount": 1520.25 },
              { "method": "cash", "count": 19, "amount": 287.50 },
              { "method": "gift-card", "count": 4, "amount": 35.00 }
            ],
            "voids": [
              { "orderNumber": "A-1042", "amount": 14.50, "reason": "customer canceled", "staff": "Jordan" }
            ],
            "cashDrawer": { "expected": 412.00, "counted": 409.50, "overShort": -2.50 },
            "closedBy": "Jordan"
          }
        }
        """;

    /// <summary>Seven days of sales, ranked items, and a null comparison for a store's first week.</summary>
    private const string WeeklySalesSummarySettings = """{ "templateName": "report.weekly-sales", "recipients": ["owner@example.com"] }""";

    private const string WeeklySalesSummary = """
        {
          "reportData": {
            "weekStart": "2026-11-02",
            "weekEnd": "2026-11-08",
            "totalSales": 11904.30,
            "orderCount": 563,
            "averageTicket": 21.14,
            "days": [
              { "date": "2026-11-02", "sales": 1203.10, "orders": 58 },
              { "date": "2026-11-03", "sales": 1388.45, "orders": 66 },
              { "date": "2026-11-04", "sales": 1512.00, "orders": 71 },
              { "date": "2026-11-05", "sales": 1490.25, "orders": 70 },
              { "date": "2026-11-06", "sales": 2104.80, "orders": 99 },
              { "date": "2026-11-07", "sales": 2510.60, "orders": 118 },
              { "date": "2026-11-08", "sales": 1695.10, "orders": 81 }
            ],
            "topItems": [
              { "rank": 1, "sku": "PIZ-MARG-14", "name": "Margherita 14\"", "quantity": 142, "sales": 2414.00 },
              { "rank": 2, "sku": "PIZ-PEP-14", "name": "Pepperoni 14\"", "quantity": 131, "sales": 2358.00 },
              { "rank": 3, "sku": "SID-KNOTS", "name": "Garlic Knots", "quantity": 96, "sales": 576.00 }
            ],
            "channels": { "online": 0.62, "counter": 0.31, "phone": 0.07 },
            "previousWeek": null
          }
        }
        """;

    /// <summary>A security alert: severity, counts, booleans, and nested event detail.</summary>
    private const string SecurityEventSettings = """{ "templateName": "report.security-event", "recipients": ["admin@example.com", "security@example.com"] }""";

    private const string SecurityEvent = """
        {
          "reportData": {
            "eventKey": "device.auth.failed",
            "severity": "critical",
            "occurredAt": "2026-11-10T03:14:07Z",
            "summary": "Repeated failed authentication from an unknown device key",
            "attempts": 5,
            "windowSeconds": 60,
            "acknowledged": false,
            "source": { "deviceKey": "printer-kitchen-9", "ipAddress": "203.0.113.42", "userAgent": "OOSPrintBridge/2.1" },
            "actionsTaken": ["device key locked", "admins notified"],
            "relatedEventIds": ["0193a1f2-7c4e-7b1a-9d2e-5f6a7b8c9d0e", "0193a1f2-8a11-7c3b-8e4f-6a7b8c9d0e1f"]
          }
        }
        """;

    public static TheoryData<string, string, string> Scenarios => new()
    {
        { nameof(EndOfDay), EndOfDaySettings, EndOfDay },
        { nameof(WeeklySalesSummary), WeeklySalesSummarySettings, WeeklySalesSummary },
        { nameof(SecurityEvent), SecurityEventSettings, SecurityEvent },
    };

    /// <summary>The report event as a handler will read it once event types exist.</summary>
    private sealed record ReportEvent(Dictionary<string, JsonElement> ReportData);

    private static ReportEvent ReadEvent(string settingsJson, string eventJson)
    {
        Assert.True(RuleActionSettings.TryReadEvent(Context(Key, settingsJson, eventJson), out ReportEvent? value, out var error), error);
        return value;
    }

    private static EmailReportSettings ReadSettings(string settingsJson)
    {
        Assert.True(RuleActionSettings.TryReadSettings(Context(Key, settingsJson), out EmailReportSettings? value, out var error), error);
        return value;
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task Invoke_ValidReport_Succeeds(string scenario, string settingsJson, string eventJson)
    {
        var result = await new EmailReportAction().InvokeAsync(Context(Key, settingsJson, eventJson), CancellationToken.None);

        Assert.True(result.Status == RuleActionStatus.Success, $"{scenario}: {result.ErrorMessage}");
        Assert.Null(result.JobId); // service actions never produce device jobs
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Event_ValidReport_PreservesEveryDataValue(string scenario, string settingsJson, string eventJson)
    {
        _ = scenario;
        AssertDataPreserved(eventJson, "reportData", ReadEvent(settingsJson, eventJson).ReportData);
    }

    [Fact]
    public void Input_EndOfDay_KeepsSettingsAndEventApart()
    {
        var settings = ReadSettings(EndOfDaySettings);
        Assert.Equal("report.end-of-day", settings.TemplateName);
        Assert.Equal(["manager@example.com", "owner@example.com"], settings.Recipients);

        var p = ReadEvent(EndOfDaySettings, EndOfDay);
        Assert.Equal(1842.75m, p.ReportData["grossSales"].GetDecimal());
        Assert.Equal(3, p.ReportData["payments"].GetArrayLength());
        Assert.Equal(-2.50m, p.ReportData["cashDrawer"].GetProperty("overShort").GetDecimal());
    }

    [Fact]
    public void Event_WeeklySalesSummary_KeepsSevenDaysAndNullComparison()
    {
        var p = ReadEvent(WeeklySalesSummarySettings, WeeklySalesSummary);
        Assert.Equal(7, p.ReportData["days"].GetArrayLength());
        Assert.Equal("Margherita 14\"", p.ReportData["topItems"][0].GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, p.ReportData["previousWeek"].ValueKind);
    }

    [Fact]
    public void Event_SecurityEvent_KeepsSeverityCountsAndFlags()
    {
        var p = ReadEvent(SecurityEventSettings, SecurityEvent);
        Assert.Equal("critical", p.ReportData["severity"].GetString());
        Assert.Equal(5, p.ReportData["attempts"].GetInt32());
        Assert.Equal(JsonValueKind.False, p.ReportData["acknowledged"].ValueKind);
        Assert.Equal("203.0.113.42", p.ReportData["source"].GetProperty("ipAddress").GetString());
    }

    [Fact]
    public async Task Invoke_EmptyReportData_Succeeds()
    {
        // A template with no fields is valid.
        const string settings = """{ "templateName": "report.heartbeat", "recipients": ["admin@example.com"] }""";
        var result = await new EmailReportAction().InvokeAsync(Context(Key, settings, """{ "reportData": {} }"""), CancellationToken.None);
        Assert.Equal(RuleActionStatus.Success, result.Status);
    }

    [Theory]
    [InlineData("missing settings", null)]
    [InlineData("missing templateName", """{ "recipients": ["a@example.com"] }""")]
    [InlineData("null templateName", """{ "templateName": null, "recipients": ["a@example.com"] }""")]
    [InlineData("blank templateName", """{ "templateName": "  ", "recipients": ["a@example.com"] }""")]
    [InlineData("missing recipients", """{ "templateName": "t" }""")]
    [InlineData("null recipients", """{ "templateName": "t", "recipients": null }""")]
    [InlineData("no recipients", """{ "templateName": "t", "recipients": [] }""")]
    [InlineData("blank recipient", """{ "templateName": "t", "recipients": ["a@example.com", ""] }""")]
    [InlineData("settings not an object", """["t", ["a@example.com"]]""")]
    public async Task Invoke_InvalidSettings_FailsPermanently(string problem, string? settingsJson)
    {
        var result = await new EmailReportAction().InvokeAsync(Context(Key, settingsJson, EndOfDay), CancellationToken.None);

        Assert.True(result.Status == RuleActionStatus.PermanentFailure, $"{problem}: got {result.Status}");
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage), problem);
    }

    [Fact]
    public async Task Invoke_Retry_SameInputStillSucceeds()
    {
        // At-least-once delivery: a later attempt with the same input must behave the same.
        var action = new EmailReportAction();
        var first = Context(Key, EndOfDaySettings, EndOfDay);
        var retry = first with { Attempt = 2 };

        Assert.Equal(RuleActionStatus.Success, (await action.InvokeAsync(first, CancellationToken.None)).Status);
        Assert.Equal(RuleActionStatus.Success, (await action.InvokeAsync(retry, CancellationToken.None)).Status);
    }

    [Fact]
    public void Attribute_DeclaresServiceActionWithoutDeviceType()
    {
        var attribute = typeof(EmailReportAction).GetCustomAttribute<RuleActionAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(Key, attribute.Key);
        Assert.Equal(RuleActionKind.Service, attribute.Kind);
        Assert.Null(attribute.TargetDeviceType);
        Assert.Equal(typeof(EmailReportSettings), attribute.SettingsType);
    }
}
