using System.Text.Json;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

namespace OpenOrderSystem.Core.Tests.Services.Ordering.Scheduling;

/// <summary>Holiday names, stored the way the config store stores schedules (web JSON defaults).</summary>
public sealed class ScheduleOverrideTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void A_holiday_saved_before_names_existed_still_reads_without_one()
    {
        const string stored = """{"date":"2026-12-25","day":{"start":"00:00:00","end":"00:00:00"}}""";

        var holiday = JsonSerializer.Deserialize<ScheduleOverride>(stored, Web)!;

        Assert.Equal(new DateOnly(2026, 12, 25), holiday.Date);
        Assert.True(holiday.Day.IsClosed);
        Assert.Null(holiday.Name);
    }

    [Fact]
    public void A_holiday_keeps_its_name_through_a_save()
    {
        var holiday = new ScheduleOverride(new DateOnly(2026, 12, 31), new ScheduleDay(new(9, 0), new(15, 0)), "New Year's Eve");

        var read = JsonSerializer.Deserialize<ScheduleOverride>(JsonSerializer.Serialize(holiday, Web), Web);

        Assert.Equal(holiday, read);
    }
}
