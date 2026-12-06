using PCS.Domain.Common;

namespace PCS.Domain.Entities.Planning;

/// <summary>
/// Immutable copy of the exact calendar definition resolved during a schedule run.
/// CalendarId is informational and intentionally has no FK to mutable ProjectCalendar.
/// </summary>
public sealed class ProjectScheduleRunCalendar : AuditableEntity
{
    public Guid ProjectScheduleRunId { get; set; }

    public Guid CalendarId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string TimeZoneId { get; set; } = "UTC";

    public decimal WorkingHoursPerDay { get; set; }

    public string DefinitionJson { get; set; } = "{}";

    public ProjectScheduleRun ProjectScheduleRun { get; set; } = null!;

    public ICollection<ProjectScheduleActivity> Activities { get; set; }
        = new List<ProjectScheduleActivity>();
}
