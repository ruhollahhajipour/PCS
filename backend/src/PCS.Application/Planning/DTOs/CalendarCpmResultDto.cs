namespace PCS.Application.Planning.DTOs;

/// <summary>
/// Date/time based CPM result. Instants are UTC; calendar wall-clock rules are
/// interpreted using each resolved activity calendar's time zone.
/// </summary>
public sealed class CalendarCpmResultDto
{
    public Guid ProjectId { get; set; }
    public DateTimeOffset ProjectStartUtc { get; set; }
    public DateTimeOffset ProjectFinishUtc { get; set; }
    public decimal ProjectDurationWorkingHours { get; set; }
    public int TotalActivities { get; set; }
    public int CriticalActivitiesCount { get; set; }
    public List<CalendarCpmActivityDto> Activities { get; set; } = [];
    public List<string> CriticalPath { get; set; } = [];
}

public sealed class CalendarCpmActivityDto
{
    public Guid ActivityId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid CalendarId { get; set; }
    public DateTimeOffset EarlyStartUtc { get; set; }
    public DateTimeOffset EarlyFinishUtc { get; set; }
    public DateTimeOffset LateStartUtc { get; set; }
    public DateTimeOffset LateFinishUtc { get; set; }
    public decimal DurationWorkingHours { get; set; }
    public decimal TotalFloatHours { get; set; }
    public decimal FreeFloatHours { get; set; }
    public bool IsCritical { get; set; }
}
