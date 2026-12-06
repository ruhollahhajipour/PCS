using PCS.Domain.Common;

namespace PCS.Domain.Entities.Planning;

public class ProjectCalendar : AuditableEntity
{
    // ==========================================
    // Project
    // ==========================================

    public Guid ProjectId { get; set; }


    // ==========================================
    // Calendar
    // ==========================================

    // Example:
    // Standard Calendar
    // Shutdown Calendar
    // Night Shift
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>
    /// IANA or Windows time-zone identifier used for calendar working intervals.
    /// Defaults to UTC until the project calendar is explicitly configured.
    /// </summary>
    public string TimeZoneId { get; set; } = "UTC";


    // ==========================================
    // Working Time
    // ==========================================

    public int WorkingDaysPerWeek { get; set; }

    public decimal WorkingHoursPerDay { get; set; }


    // Default working week

    public bool SaturdayWorking { get; set; }

    public bool SundayWorking { get; set; }

    public bool MondayWorking { get; set; }

    public bool TuesdayWorking { get; set; }

    public bool WednesdayWorking { get; set; }

    public bool ThursdayWorking { get; set; }

    public bool FridayWorking { get; set; }


    // ==========================================
    // Shift Time
    // ==========================================

    public TimeOnly? WorkStart { get; set; }

    public TimeOnly? WorkFinish { get; set; }


    // ==========================================
    // Calendar Status
    // ==========================================

    public bool IsDefault { get; set; }

    public bool IsActive { get; set; } = true;


    // ==========================================
    // Navigation
    // ==========================================

    public Project Project { get; set; } = null!;

    public ICollection<ProjectCalendarDay> Days { get; set; }
        = new List<ProjectCalendarDay>();

    public ICollection<Activity> Activities { get; set; }
        = new List<Activity>();
}
