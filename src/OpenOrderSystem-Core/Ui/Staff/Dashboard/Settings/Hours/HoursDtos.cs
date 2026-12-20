// OpenOrderSystem.Core/Ui/Staff/Dashboard/Settings/Hours/HoursDtos.cs

using System.ComponentModel.DataAnnotations;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.Hours;

/// <summary>The General tab: time zone, end of day and the main weekly hours.</summary>
public class HoursGeneralDto
{
    /// <summary>The site's IANA time zone, such as <c>America/Detroit</c>.</summary>
    [Required(ErrorMessage = "Choose the store's time zone.")]
    public string? TimeZone { get; set; }

    /// <summary>Local time the business day rolls over. Hours after it belong to the next business day.</summary>
    [Required(ErrorMessage = "Choose when the business day ends.")]
    public TimeOnly? EndOfDay { get; set; }

    /// <summary>The main schedule's weekly hours, indexed by <see cref="DayOfWeek"/> (0 is Sunday).</summary>
    public List<HoursDayDto> Days { get; set; } = HoursDayDto.Week();
}

/// <summary>One channel's hours, edited in a dialog on the Channel hours tab.</summary>
public class ChannelHoursDto
{
    /// <summary>The channel the schedule had when the dialog opened, or <c>null</c> when adding one.</summary>
    public string? OriginalChannel { get; set; }

    [Required(ErrorMessage = "Choose a channel.")]
    public string? Channel { get; set; }

    [Required(ErrorMessage = "Give these hours a name.")]
    [StringLength(60)]
    public string? Name { get; set; }

    /// <summary>The weekly hours, indexed by <see cref="DayOfWeek"/> (0 is Sunday).</summary>
    public List<HoursDayDto> Days { get; set; } = HoursDayDto.Week();
}

/// <summary>A holiday, edited in a dialog on the Holidays tab: the main hours that day, and each channel's.</summary>
public class HolidayDto : HoursDayDto
{
    /// <summary>The date when the dialog opened, or <c>null</c> when adding one.</summary>
    public DateOnly? OriginalDate { get; set; }

    [Required(ErrorMessage = "Choose a date.")]
    public DateOnly? Date { get; set; }

    /// <summary>An optional name, such as "Christmas". Blank means none.</summary>
    [StringLength(MaxNameLength, ErrorMessage = "Keep the name to {1} characters or fewer.")]
    public string? Name { get; set; }

    /// <summary>The longest a holiday's name can be.</summary>
    public const int MaxNameLength = 60;

    /// <summary>The name trimmed, or <c>null</c> when it's blank.</summary>
    public string? CleanName => string.IsNullOrWhiteSpace(Name) ? null : Name.Trim();

    /// <summary>What each channel does that day. Ignored when the store is closed: every channel closes with it.</summary>
    public List<HolidayChannelDto> Channels { get; set; } = [];
}

/// <summary>What a channel does on a holiday.</summary>
public enum HolidayChannelMode
{
    /// <summary>Its usual hours, cut to the holiday's main hours. Stores nothing for the channel.</summary>
    Usual,

    /// <summary>The same hours as the main schedule that day.</summary>
    Same,

    /// <summary>Hours of its own that day, still within the main hours.</summary>
    Custom,

    /// <summary>Closed that day, though the store is open.</summary>
    Closed,
}

/// <summary>One channel's hours on a holiday.</summary>
public class HolidayChannelDto
{
    /// <summary>The channel's key.</summary>
    public string Channel { get; set; } = string.Empty;

    public HolidayChannelMode Mode { get; set; }

    /// <summary>Used when <see cref="Mode"/> is <see cref="HolidayChannelMode.Custom"/>.</summary>
    public TimeOnly? Start { get; set; }

    /// <summary>Used when <see cref="Mode"/> is <see cref="HolidayChannelMode.Custom"/>.</summary>
    public TimeOnly? End { get; set; }
}

/// <summary>A day's hours in a form: open or closed, and the times when open.</summary>
public class HoursDayDto
{
    public bool Open { get; set; }

    public TimeOnly? Start { get; set; }

    public TimeOnly? End { get; set; }

    /// <summary>Seven closed days, indexed by <see cref="DayOfWeek"/>.</summary>
    public static List<HoursDayDto> Week() => Enumerable.Range(0, 7).Select(_ => new HoursDayDto()).ToList();

    /// <summary>A schedule's weekly hours, indexed by <see cref="DayOfWeek"/>. A missing day is closed.</summary>
    public static List<HoursDayDto> Week(Schedule? schedule) => Enumerable.Range(0, 7)
        .Select(d => From(schedule?.Days.GetValueOrDefault((DayOfWeek)d)))
        .ToList();

    public static HoursDayDto From(ScheduleDay? day) => day is null || day.IsClosed
        ? new HoursDayDto()
        : new HoursDayDto { Open = true, Start = day.Start, End = day.End };

    /// <summary>The stored day: closed (start equals end) unless open with both times.</summary>
    public ScheduleDay ToScheduleDay() => Open && Start is { } start && End is { } end
        ? new ScheduleDay(start, end)
        : new ScheduleDay(default, default);

    /// <summary>Weekly hours as stored, keyed by <see cref="DayOfWeek"/>.</summary>
    public static Dictionary<DayOfWeek, ScheduleDay> ToWeek(IReadOnlyList<HoursDayDto> days) =>
        Enumerable.Range(0, 7).ToDictionary(d => (DayOfWeek)d, d => days[d].ToScheduleDay());
}

/// <summary>What <c>_WeekEditor.cshtml</c> needs: a week of hours, and whether this form's errors are showing.</summary>
/// <param name="Days">The weekly hours, indexed by <see cref="DayOfWeek"/>. Posted as <c>Days[0]</c>…<c>Days[6]</c>.</param>
/// <param name="ShowErrors">
/// Whether to show validation errors. Several dialogs on a page post the same field names, so only the one whose
/// form was posted shows them.
/// </param>
public sealed record WeekEditorModel(IReadOnlyList<HoursDayDto> Days, bool ShowErrors);
