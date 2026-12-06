namespace PCS.Application.Planning.DTOs;

public class CpmResultDto
{
    public Guid ProjectId { get; set; }


    // Total project duration based on CPM calculation
    public int ProjectDuration { get; set; }

    /// <summary>Project schedule anchor and finish instants, expressed in UTC.</summary>
    public DateTimeOffset? ProjectStartAt { get; set; }

    public DateTimeOffset? ProjectFinishAt { get; set; }

    public long ProjectDurationWorkingMinutes { get; set; }


    public int TotalActivities { get; set; }


    public int CriticalActivitiesCount { get; set; }


    public List<CpmActivityDto> Activities { get; set; }
        = new();


    // Activity IDs in critical sequence
    public List<string> CriticalPath { get; set; }
    = new();
}



public class CpmActivityDto
{
    public Guid Id { get; set; }


    public string Code { get; set; }
        = string.Empty;


    public string Name { get; set; }
        = string.Empty;


    public int Duration { get; set; }


    // Forward Pass

    public int EarlyStart { get; set; }

    public int EarlyFinish { get; set; }


    // Backward Pass

    public int LateStart { get; set; }

    public int LateFinish { get; set; }

    /// <summary>Calendar-aware CPM dates, expressed in UTC.</summary>
    public DateTimeOffset? EarlyStartAt { get; set; }

    public DateTimeOffset? EarlyFinishAt { get; set; }

    public DateTimeOffset? LateStartAt { get; set; }

    public DateTimeOffset? LateFinishAt { get; set; }


    // Float

    public int TotalFloat { get; set; }

    public int FreeFloat { get; set; }

    public int DrivingFloat { get; set; }

    /// <summary>Exact float values measured in the activity calendar's working minutes.</summary>
    public long TotalFloatWorkingMinutes { get; set; }

    public long FreeFloatWorkingMinutes { get; set; }

    public long DrivingFloatWorkingMinutes { get; set; }

    public bool IsCritical { get; set; }
}