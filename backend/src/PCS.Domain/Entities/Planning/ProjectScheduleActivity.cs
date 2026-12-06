using PCS.Domain.Common;

namespace PCS.Domain.Entities.Planning;

/// <summary>
/// Immutable per-activity result and source identity for one schedule run.
/// ActivityId is intentionally not an FK so historical results survive activity deletion.
/// </summary>
public sealed class ProjectScheduleActivity : AuditableEntity
{
    public Guid ProjectScheduleRunId { get; set; }

    public Guid ActivityId { get; set; }

    public Guid ProjectScheduleRunCalendarId { get; set; }

    public string ActivityCode { get; set; } = string.Empty;

    public string ActivityName { get; set; } = string.Empty;

    public string WbsCode { get; set; } = string.Empty;

    public string WbsName { get; set; } = string.Empty;

    public int DurationDays { get; set; }

    public bool IsMilestone { get; set; }

    public decimal DurationWorkingHours { get; set; }

    public DateTimeOffset EarlyStartUtc { get; set; }

    public DateTimeOffset EarlyFinishUtc { get; set; }

    public DateTimeOffset LateStartUtc { get; set; }

    public DateTimeOffset LateFinishUtc { get; set; }

    public decimal TotalFloatHours { get; set; }

    public decimal FreeFloatHours { get; set; }

    public decimal DrivingFloatHours { get; set; }

    public bool IsCritical { get; set; }

    public ProjectScheduleRun ProjectScheduleRun { get; set; } = null!;

    public ProjectScheduleRunCalendar CalendarSnapshot { get; set; } = null!;
}
