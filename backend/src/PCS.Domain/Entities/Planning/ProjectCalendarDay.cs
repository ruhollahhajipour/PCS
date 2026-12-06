using PCS.Domain.Common;

namespace PCS.Domain.Entities.Planning;

/// <summary>
/// A recurring weekday definition or a date-specific calendar exception.
/// DayOfWeek follows System.DayOfWeek: Sunday = 0 through Saturday = 6.
/// Exactly one of DayOfWeek or ExceptionDate must be populated.
/// Working intervals are stored as a versioned JSON array so multiple shifts,
/// split shifts and overnight intervals can be represented without provider-specific columns.
/// </summary>
public class ProjectCalendarDay : AuditableEntity
{
    public Guid CalendarId { get; set; }

    public int? DayOfWeek { get; set; }

    public DateOnly? ExceptionDate { get; set; }

    public bool IsWorkingDay { get; set; }

    public string IntervalsJson { get; set; } = "[]";

    public string? Name { get; set; }

    public ProjectCalendar Calendar { get; set; } = null!;
}
