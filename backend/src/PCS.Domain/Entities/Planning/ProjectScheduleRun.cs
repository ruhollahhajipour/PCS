using PCS.Domain.Common;

namespace PCS.Domain.Entities.Planning;

/// <summary>
/// Immutable calculation run for a project schedule. Publishing changes only
/// lifecycle metadata; the calculation inputs and child snapshots are retained.
/// </summary>
public sealed class ProjectScheduleRun : AuditableEntity
{
    public Guid ProjectId { get; set; }

    public int RunNumber { get; set; }

    public DateTimeOffset ProjectStartUtc { get; set; }

    public DateTimeOffset? DataDateUtc { get; set; }

    public DateTimeOffset ProjectFinishUtc { get; set; }

    public decimal ProjectDurationWorkingHours { get; set; }

    public string EngineVersion { get; set; } = string.Empty;

    public string InputHash { get; set; } = string.Empty;

    /// <summary>Preview, Published, or Superseded.</summary>
    public string Status { get; set; } = "Preview";

    public bool IsCurrent { get; set; }

    public DateTimeOffset? PublishedAtUtc { get; set; }

    public string? PublishedBy { get; set; }

    public Project Project { get; set; } = null!;

    public ICollection<ProjectScheduleRunCalendar> Calendars { get; set; }
        = new List<ProjectScheduleRunCalendar>();

    public ICollection<ProjectScheduleActivity> Activities { get; set; }
        = new List<ProjectScheduleActivity>();
}
