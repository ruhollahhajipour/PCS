using PCS.Application.Planning.DTOs;
using PCS.Application.Planning.Interfaces;

namespace PCS.Application.Planning.Services;

public class PmsGanttService : IPmsGanttService
{
    private readonly IActivityRepository _repository;
    private readonly ICpmScheduler _cpmScheduler;

    public PmsGanttService(
        IActivityRepository repository,
        ICpmScheduler cpmScheduler)
    {
        _repository = repository;
        _cpmScheduler = cpmScheduler;
    }

    public async Task<GanttProjectDto> GetGanttAsync(
        Guid projectId)
    {
        CpmResultDto cpmResult = await _cpmScheduler.CalculateProjectAsync(projectId);
        Dictionary<Guid, CpmActivityDto> cpmLookup = cpmResult.Activities
            .ToDictionary(activity => activity.Id);

        var activities =
            await _repository
                .GetProjectActivitiesAsync(projectId);

        var orderedActivities =
            activities
                .OrderBy(x => cpmLookup.TryGetValue(x.Id, out CpmActivityDto? calculated)
                    ? calculated.EarlyStartAt
                    : null)
                .ThenBy(x => x.Code, StringComparer.Ordinal)
                .ToList();

        // ---------------------------------------------------------
        // Activity lookup
        // Used to resolve relationship IDs to activity codes.
        // ---------------------------------------------------------
        var activityLookup =
            orderedActivities
                .ToDictionary(
                    x => x.Id,
                    x => x);

        // ---------------------------------------------------------
        // Project duration
        //
        // Keep the existing CPM-relative duration calculation
        // for compatibility with the current Gantt implementation.
        // Real calendar dates are exposed separately through
        // PlannedStart / PlannedFinish / ActualStart / ActualFinish.
        // ---------------------------------------------------------
        var duration = cpmResult.ProjectDuration;

        // ---------------------------------------------------------
        // DTO mapping
        // ---------------------------------------------------------
        var ganttActivities =
            orderedActivities
                .Select(x =>
                {
                    CpmActivityDto calculated = cpmLookup[x.Id];
                    var finish = calculated.EarlyFinish;

                    // -------------------------------------------------
                    // Predecessors
                    // -------------------------------------------------
                    var predecessors =
                        x.Predecessors
                            .Where(r =>
                                r.IsActive &&
                                activityLookup.ContainsKey(
                                    r.PredecessorId))
                            .OrderBy(r => r.Type)
                            .ThenBy(r => r.Lag)
                            .Select(r =>
                            {
                                var predecessor =
                                    activityLookup[
                                        r.PredecessorId];

                                return new GanttRelationshipDto
                                {
                                    ActivityId =
                                        predecessor.Id,

                                    Code =
                                        predecessor.Code,

                                    Type =
                                        string.IsNullOrWhiteSpace(
                                            r.Type)
                                            ? "FS"
                                            : r.Type,

                                    Lag =
                                        r.Lag
                                };
                            })
                            .ToList();

                    // -------------------------------------------------
                    // Successors
                    // -------------------------------------------------
                    var successors =
                        x.Successors
                            .Where(r =>
                                r.IsActive &&
                                activityLookup.ContainsKey(
                                    r.SuccessorId))
                            .OrderBy(r => r.Type)
                            .ThenBy(r => r.Lag)
                            .Select(r =>
                            {
                                var successor =
                                    activityLookup[
                                        r.SuccessorId];

                                return new GanttRelationshipDto
                                {
                                    ActivityId =
                                        successor.Id,

                                    Code =
                                        successor.Code,

                                    Type =
                                        string.IsNullOrWhiteSpace(
                                            r.Type)
                                            ? "FS"
                                            : r.Type,

                                    Lag =
                                        r.Lag
                                };
                            })
                            .ToList();

                    return new GanttActivityDto
                    {
                        // =============================================
                        // Identity
                        // =============================================
                        Id =
                            x.Id,

                        Code =
                            x.Code,

                        Name =
                            x.Name,

                        Description =
                            x.Description,

                        // =============================================
                        // Current Gantt compatibility
                        // =============================================
                        Start =
                            Math.Max(
                                0,
                                calculated.EarlyStart),

                        Finish =
                            finish,

                        Duration =
                            Math.Max(
                                0,
                                x.Duration),

                        // =============================================
                        // Planned Schedule
                        // =============================================
                        PlannedStart =
                            x.PlannedStart,

                        PlannedFinish =
                            x.PlannedFinish,

                        // =============================================
                        // Actual Schedule
                        // =============================================
                        ActualStart =
                            x.ActualStart,

                        ActualFinish =
                            x.ActualFinish,

                        RemainingDuration =
                            Math.Max(
                                0,
                                x.RemainingDuration),

                        // =============================================
                        // Constraint
                        // =============================================
                        ConstraintType =
                            string.IsNullOrWhiteSpace(
                                x.ConstraintType)
                                ? "ASAP"
                                : x.ConstraintType,

                        ConstraintDate =
                            x.ConstraintDate,

                        // =============================================
                        // Progress / Weight
                        // =============================================
                        Progress =
                            x.Progress,

                        Weight =
                            x.Weight,

                        // =============================================
                        // Cost / EVM
                        // =============================================
                        Budget =
                            x.Budget,

                        ActualCost =
                            x.ActualCost,

                        EarnedValue =
                            x.EarnedValue,

                        // =============================================
                        // CPM
                        // =============================================
                        EarlyStart =
                            calculated.EarlyStart,

                        EarlyFinish =
                            calculated.EarlyFinish,

                        LateStart =
                            calculated.LateStart,

                        LateFinish =
                            calculated.LateFinish,

                        EarlyStartAt =
                            calculated.EarlyStartAt,

                        EarlyFinishAt =
                            calculated.EarlyFinishAt,

                        LateStartAt =
                            calculated.LateStartAt,

                        LateFinishAt =
                            calculated.LateFinishAt,

                        TotalFloat =
                            calculated.TotalFloat,

                        FreeFloat =
                            calculated.FreeFloat,

                        DrivingFloat =
                            calculated.DrivingFloat,

                        TotalFloatWorkingMinutes =
                            calculated.TotalFloatWorkingMinutes,

                        FreeFloatWorkingMinutes =
                            calculated.FreeFloatWorkingMinutes,

                        DrivingFloatWorkingMinutes =
                            calculated.DrivingFloatWorkingMinutes,

                        // Compatibility with current Gantt
                        Float =
                            x.TotalFloat,

                        IsCritical =
                            calculated.IsCritical,

                        // =============================================
                        // Status
                        // =============================================
                        Status =
                            string.IsNullOrWhiteSpace(
                                x.Status)
                                ? "NotStarted"
                                : x.Status,

                        IsMilestone =
                            x.IsMilestone,

                        // =============================================
                        // WBS Context
                        // =============================================
                        WbsNodeId =
                            x.WbsNodeId,

                        CalendarId =
                            x.CalendarId,

                        WbsCode =
                            x.WbsNode?.Code,

                        WbsName =
                            x.WbsNode?.Name,

                        WbsLevel =
                            x.WbsNode?.Level ?? 0,

                        // =============================================
                        // Relationships
                        // =============================================
                        Predecessors =
                            predecessors,

                        Successors =
                            successors
                    };
                })
                .ToList();

        return new GanttProjectDto
        {
            ProjectId =
                projectId,

            Duration =
                Math.Max(
                    duration,
                    1),

            Activities =
                ganttActivities
        };
    }
}