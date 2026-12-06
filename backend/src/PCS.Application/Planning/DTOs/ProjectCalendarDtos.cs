namespace PCS.Application.Planning.DTOs;

public sealed class CalendarWorkingIntervalDto
{
    /// <summary>Local hour in the range [0, 24).</summary>
    public decimal StartHour { get; set; }

    /// <summary>Local hour in the range [0, 24).</summary>
    public decimal EndHour { get; set; }

    /// <summary>0 for same-day finish, 1 for an overnight finish.</summary>
    public int EndDayOffset { get; set; }
}

public sealed class ProjectCalendarDayDto
{
    /// <summary>System.DayOfWeek: Sunday = 0 through Saturday = 6.</summary>
    public int? DayOfWeek { get; set; }

    /// <summary>Set for a date-specific exception instead of DayOfWeek.</summary>
    public DateOnly? ExceptionDate { get; set; }

    public bool IsWorkingDay { get; set; }

    public string? Name { get; set; }

    public List<CalendarWorkingIntervalDto> Intervals { get; set; } = [];
}

public class SaveProjectCalendarDto
{
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string TimeZoneId { get; set; } = "UTC";

    public bool IsDefault { get; set; }

    /// <summary>
    /// Must contain exactly one recurring definition for each weekday (0-6).
    /// Date-specific exceptions are additional rows with ExceptionDate set.
    /// </summary>
    public List<ProjectCalendarDayDto> Days { get; set; } = [];
}

public sealed class ProjectCalendarDto : SaveProjectCalendarDto
{
    public Guid Id { get; set; }

    public int WorkingDaysPerWeek { get; set; }

    public decimal WorkingHoursPerDay { get; set; }

    public bool IsActive { get; set; }
}

public sealed class SetActivityCalendarDto
{
    /// <summary>Null means inherit the project's default calendar.</summary>
    public Guid? CalendarId { get; set; }
}
