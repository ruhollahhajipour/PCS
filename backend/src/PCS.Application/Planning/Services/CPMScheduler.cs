using PCS.Application.Planning.DTOs;
using PCS.Application.Planning.Interfaces;
using PCS.Domain.Entities.Planning;

namespace PCS.Application.Planning.Services;

public sealed class CpmScheduler : ICpmScheduler
{
    private readonly IActivityRepository _activityRepository;
    private readonly IActivityRelationshipRepository _relationshipRepository;
    private readonly IProjectCalendarRepository _calendarRepository;
    private readonly CalendarWorkingTimeCalculator _workingTime;

    public CpmScheduler(
        IActivityRepository activityRepository,
        IActivityRelationshipRepository relationshipRepository,
        IProjectCalendarRepository calendarRepository,
        CalendarWorkingTimeCalculator workingTime)
    {
        _activityRepository = activityRepository;
        _relationshipRepository = relationshipRepository;
        _calendarRepository = calendarRepository;
        _workingTime = workingTime;
    }

    private async Task<List<Activity>> LoadActivities(Guid projectId)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("ProjectId is required.", nameof(projectId));
        }

        List<Activity> activities = await _activityRepository.GetProjectActivitiesAsync(projectId);
        Activity? invalidActivity = activities.FirstOrDefault(x =>
            x.Duration < 0 || x.ProjectId != projectId);

        if (invalidActivity is not null)
        {
            throw new InvalidOperationException(
                invalidActivity.Duration < 0
                    ? $"Activity '{invalidActivity.Code}' has a negative duration."
                    : $"Activity '{invalidActivity.Code}' does not belong to project '{projectId}'.");
        }

        return activities;
    }

    private async Task<List<ActivityRelationship>> LoadRelationships(
        Guid projectId,
        IReadOnlyCollection<Activity> activities)
    {
        List<ActivityRelationship> relationships =
            await _relationshipRepository.GetByProjectAsync(projectId);

        return CpmNetworkValidator.Validate(projectId, activities, relationships).ToList();
    }

    private async Task<(ProjectCalendar DefaultCalendar, Dictionary<Guid, ProjectCalendar> Calendars, DateTimeOffset ProjectStartAt)>
        LoadCalendarContextAsync(Guid projectId)
    {
        List<ProjectCalendar> calendars = await _calendarRepository.GetProjectCalendarsAsync(projectId);
        ProjectCalendar[] defaults = calendars
            .Where(calendar => calendar.IsDefault && calendar.IsActive)
            .ToArray();

        if (defaults.Length != 1)
        {
            throw new InvalidOperationException(
                defaults.Length == 0
                    ? "The project has no active default calendar. Configure a default calendar before scheduling."
                    : "The project has more than one active default calendar. Correct the calendar configuration before scheduling.");
        }

        ProjectCalendar defaultCalendar = defaults[0];
        if (defaultCalendar.Project is null)
        {
            throw new InvalidOperationException(
                "The project calendar repository did not load the owning project.");
        }

        Dictionary<Guid, ProjectCalendar> calendarMap = calendars
            .Where(calendar => calendar.IsActive)
            .ToDictionary(calendar => calendar.Id);

        DateTimeOffset projectStartAt = _workingTime.GetFirstWorkingInstant(
            defaultCalendar,
            defaultCalendar.Project.StartDate);

        return (defaultCalendar, calendarMap, projectStartAt);
    }

    private static ProjectCalendar ResolveActivityCalendar(
        Activity activity,
        ProjectCalendar defaultCalendar,
        IReadOnlyDictionary<Guid, ProjectCalendar> calendars)
    {
        if (!activity.CalendarId.HasValue)
        {
            return defaultCalendar;
        }

        if (!calendars.TryGetValue(activity.CalendarId.Value, out ProjectCalendar? calendar))
        {
            throw new InvalidOperationException(
                $"Activity '{activity.Code}' references an inactive or inaccessible calendar.");
        }

        if (calendar.ProjectId != activity.ProjectId)
        {
            throw new InvalidOperationException(
                $"Activity '{activity.Code}' references a calendar from another project.");
        }

        return calendar;
    }

    private static string NormalizeRelationshipType(ActivityRelationship relationship) =>
        relationship.Type.Trim().ToUpperInvariant();

    private DateTimeOffset ApplyLag(
        ProjectCalendar projectCalendar,
        DateTimeOffset instant,
        long lag)
    {
        if (lag == 0)
        {
            return instant;
        }

        return lag > 0
            ? _workingTime.AddWorkingDays(projectCalendar, instant, lag)
            : _workingTime.SubtractWorkingDays(projectCalendar, instant, Math.Abs((decimal)lag));
    }

    private DateTimeOffset AddActivityDuration(
        ProjectCalendar calendar,
        DateTimeOffset start,
        int duration) =>
        duration == 0
            ? start
            : _workingTime.AddWorkingDays(calendar, start, duration);

    private DateTimeOffset SubtractActivityDuration(
        ProjectCalendar calendar,
        DateTimeOffset finish,
        int duration) =>
        duration == 0
            ? finish
            : _workingTime.SubtractWorkingDays(calendar, finish, duration);

    public Task<CpmResultDto> ScheduleProjectAsync(Guid projectId) =>
        CalculateCoreAsync(projectId, persistLegacyFields: true);

    public Task<CpmResultDto> CalculateProjectAsync(Guid projectId) =>
        CalculateCoreAsync(projectId, persistLegacyFields: false);

    private async Task<CpmResultDto> CalculateCoreAsync(
        Guid projectId,
        bool persistLegacyFields)
    {
        List<Activity> activities = await LoadActivities(projectId);
        List<ActivityRelationship> relationships = await LoadRelationships(projectId, activities);
        List<Activity> orderedActivities = BuildTopologicalOrder(activities, relationships);
        Dictionary<Guid, Activity> activityMap = activities.ToDictionary(x => x.Id);

        (ProjectCalendar defaultCalendar,
            Dictionary<Guid, ProjectCalendar> calendars,
            DateTimeOffset projectStartAt) = await LoadCalendarContextAsync(projectId);

        Dictionary<Guid, ProjectCalendar> activityCalendars = activities.ToDictionary(
            activity => activity.Id,
            activity => ResolveActivityCalendar(activity, defaultCalendar, calendars));

        Dictionary<Guid, List<ActivityRelationship>> incoming = relationships
            .GroupBy(relationship => relationship.SuccessorId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(x => activityMap[x.PredecessorId].Code, StringComparer.Ordinal)
                    .ToList());

        var earlyStarts = new Dictionary<Guid, DateTimeOffset>(activities.Count);
        var earlyFinishes = new Dictionary<Guid, DateTimeOffset>(activities.Count);

        foreach (Activity activity in orderedActivities)
        {
            ProjectCalendar activityCalendar = activityCalendars[activity.Id];
            DateTimeOffset earliestStart = _workingTime.NormalizeToNextWorkingTime(
                activityCalendar,
                projectStartAt);

            if (incoming.TryGetValue(activity.Id, out List<ActivityRelationship>? predecessors))
            {
                foreach (ActivityRelationship relationship in predecessors)
                {
                    Activity predecessor = activityMap[relationship.PredecessorId];
                    DateTimeOffset predecessorStart = earlyStarts[predecessor.Id];
                    DateTimeOffset predecessorFinish = earlyFinishes[predecessor.Id];
                    int lag = relationship.Lag;

                    DateTimeOffset candidateStart = NormalizeRelationshipType(relationship) switch
                    {
                        "FS" => ApplyLag(defaultCalendar, predecessorFinish, lag),
                        "SS" => ApplyLag(defaultCalendar, predecessorStart, lag),
                        "FF" => SubtractActivityDuration(
                            activityCalendar,
                            ApplyLag(defaultCalendar, predecessorFinish, lag),
                            activity.Duration),
                        "SF" => SubtractActivityDuration(
                            activityCalendar,
                            ApplyLag(defaultCalendar, predecessorStart, lag),
                            activity.Duration),
                        _ => throw new InvalidOperationException(
                            $"Unsupported relationship type '{relationship.Type}'.")
                    };

                    if (candidateStart > earliestStart)
                    {
                        earliestStart = candidateStart;
                    }
                }
            }

            earliestStart = _workingTime.NormalizeToNextWorkingTime(activityCalendar, earliestStart);
            DateTimeOffset earliestFinish = AddActivityDuration(
                activityCalendar,
                earliestStart,
                activity.Duration);

            earlyStarts.Add(activity.Id, earliestStart);
            earlyFinishes.Add(activity.Id, earliestFinish);
        }

        DateTimeOffset projectFinishAt = activities.Count == 0
            ? projectStartAt
            : earlyFinishes.Values.Max();

        Dictionary<Guid, List<ActivityRelationship>> outgoing = relationships
            .GroupBy(relationship => relationship.PredecessorId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(x => activityMap[x.SuccessorId].Code, StringComparer.Ordinal)
                    .ToList());

        var lateStarts = new Dictionary<Guid, DateTimeOffset>(activities.Count);
        var lateFinishes = new Dictionary<Guid, DateTimeOffset>(activities.Count);

        foreach (Activity activity in orderedActivities.AsEnumerable().Reverse())
        {
            ProjectCalendar activityCalendar = activityCalendars[activity.Id];
            DateTimeOffset latestFinish = projectFinishAt;

            if (outgoing.TryGetValue(activity.Id, out List<ActivityRelationship>? successors))
            {
                foreach (ActivityRelationship relationship in successors)
                {
                    Activity successor = activityMap[relationship.SuccessorId];
                    DateTimeOffset successorLateStart = lateStarts[successor.Id];
                    DateTimeOffset successorLateFinish = lateFinishes[successor.Id];
                    int lag = relationship.Lag;

                    DateTimeOffset candidateFinish = NormalizeRelationshipType(relationship) switch
                    {
                        "FS" => ApplyLag(defaultCalendar, successorLateStart, -(long)lag),
                        "SS" => AddActivityDuration(
                            activityCalendar,
                            ApplyLag(defaultCalendar, successorLateStart, -(long)lag),
                            activity.Duration),
                        "FF" => ApplyLag(defaultCalendar, successorLateFinish, -(long)lag),
                        "SF" => AddActivityDuration(
                            activityCalendar,
                            ApplyLag(defaultCalendar, successorLateFinish, -(long)lag),
                            activity.Duration),
                        _ => throw new InvalidOperationException(
                            $"Unsupported relationship type '{relationship.Type}'.")
                    };

                    if (candidateFinish < latestFinish)
                    {
                        latestFinish = candidateFinish;
                    }
                }
            }

            DateTimeOffset latestStart = SubtractActivityDuration(
                activityCalendar,
                latestFinish,
                activity.Duration);

            lateStarts.Add(activity.Id, latestStart);
            lateFinishes.Add(activity.Id, latestFinish);
        }

        DateTimeOffset[] scheduleInstants = earlyStarts.Values
            .Concat(earlyFinishes.Values)
            .Concat(lateStarts.Values)
            .Concat(lateFinishes.Values)
            .Append(projectFinishAt)
            .ToArray();

        IReadOnlyDictionary<DateTimeOffset, decimal> projectWorkingOffsets =
            _workingTime.GetWorkingMinuteOffsets(
                defaultCalendar,
                projectStartAt,
                scheduleInstants);

        decimal projectDurationWorkingMinutes = projectWorkingOffsets[projectFinishAt];

        var result = new CpmResultDto
        {
            ProjectId = projectId,
            ProjectStartAt = projectStartAt,
            ProjectFinishAt = projectFinishAt,
            ProjectDurationWorkingMinutes = ToLongMinutes(projectDurationWorkingMinutes),
            ProjectDuration = ToLegacyWorkingDays(projectDurationWorkingMinutes, defaultCalendar),
            TotalActivities = activities.Count
        };

        foreach (Activity activity in activities)
        {
            ProjectCalendar activityCalendar = activityCalendars[activity.Id];
            DateTimeOffset earlyStart = earlyStarts[activity.Id];
            DateTimeOffset earlyFinish = earlyFinishes[activity.Id];
            DateTimeOffset lateStart = lateStarts[activity.Id];
            DateTimeOffset lateFinish = lateFinishes[activity.Id];

            long totalFloatMinutes = ToLongMinutes(
                _workingTime.GetSignedWorkingMinutesBetween(
                    activityCalendar,
                    earlyStart,
                    lateStart));

            long freeFloatMinutes;
            if (!outgoing.TryGetValue(activity.Id, out List<ActivityRelationship>? successors))
            {
                freeFloatMinutes = totalFloatMinutes;
            }
            else
            {
                freeFloatMinutes = successors
                    .Select(relationship =>
                    {
                        Activity successor = activityMap[relationship.SuccessorId];
                        DateTimeOffset allowedAnchor = NormalizeRelationshipType(relationship) switch
                        {
                            "FS" => ApplyLag(
                                defaultCalendar,
                                earlyStarts[successor.Id],
                                -(long)relationship.Lag),
                            "SS" => ApplyLag(
                                defaultCalendar,
                                earlyStarts[successor.Id],
                                -(long)relationship.Lag),
                            "FF" => ApplyLag(
                                defaultCalendar,
                                earlyFinishes[successor.Id],
                                -(long)relationship.Lag),
                            "SF" => ApplyLag(
                                defaultCalendar,
                                earlyFinishes[successor.Id],
                                -(long)relationship.Lag),
                            _ => throw new InvalidOperationException(
                                $"Unsupported relationship type '{relationship.Type}'.")
                        };

                        DateTimeOffset activityAnchor = NormalizeRelationshipType(relationship) switch
                        {
                            "FS" or "FF" => earlyFinish,
                            "SS" or "SF" => earlyStart,
                            _ => throw new InvalidOperationException(
                                $"Unsupported relationship type '{relationship.Type}'.")
                        };

                        return ToLongMinutes(
                            _workingTime.GetSignedWorkingMinutesBetween(
                                activityCalendar,
                                activityAnchor,
                                allowedAnchor));
                    })
                    .Min();
            }

            long drivingFloatMinutes = freeFloatMinutes;
            bool isCritical = totalFloatMinutes <= 0;

            int earlyStartOffset = ToLegacyWorkingDays(
                projectWorkingOffsets[earlyStart],
                defaultCalendar);
            int earlyFinishOffset = ToLegacyWorkingDays(
                projectWorkingOffsets[earlyFinish],
                defaultCalendar);
            int lateStartOffset = ToLegacyWorkingDays(
                projectWorkingOffsets[lateStart],
                defaultCalendar);
            int lateFinishOffset = ToLegacyWorkingDays(
                projectWorkingOffsets[lateFinish],
                defaultCalendar);

            int totalFloatDays = ToLegacyWorkingDays(totalFloatMinutes, activityCalendar);
            int freeFloatDays = ToLegacyWorkingDays(freeFloatMinutes, activityCalendar);
            int drivingFloatDays = ToLegacyWorkingDays(drivingFloatMinutes, activityCalendar);

            if (persistLegacyFields)
            {
                activity.EarlyStart = earlyStartOffset;
                activity.EarlyFinish = earlyFinishOffset;
                activity.LateStart = lateStartOffset;
                activity.LateFinish = lateFinishOffset;
                activity.TotalFloat = totalFloatDays;
                activity.FreeFloat = freeFloatDays;
                activity.DrivingFloat = drivingFloatDays;
                activity.IsCritical = isCritical;
                _activityRepository.Update(activity);
            }

            result.Activities.Add(new CpmActivityDto
            {
                Id = activity.Id,
                Code = activity.Code,
                Name = activity.Name,
                Duration = Math.Max(0, activity.Duration),
                EarlyStart = earlyStartOffset,
                EarlyFinish = earlyFinishOffset,
                LateStart = lateStartOffset,
                LateFinish = lateFinishOffset,
                EarlyStartAt = earlyStart,
                EarlyFinishAt = earlyFinish,
                LateStartAt = lateStart,
                LateFinishAt = lateFinish,
                TotalFloat = totalFloatDays,
                FreeFloat = freeFloatDays,
                DrivingFloat = drivingFloatDays,
                TotalFloatWorkingMinutes = totalFloatMinutes,
                FreeFloatWorkingMinutes = freeFloatMinutes,
                DrivingFloatWorkingMinutes = drivingFloatMinutes,
                IsCritical = isCritical
            });
        }

        result.CriticalPath = result.Activities
            .Where(activity => activity.IsCritical)
            .OrderBy(activity => activity.EarlyStartAt)
            .ThenBy(activity => activity.EarlyFinishAt)
            .ThenBy(activity => activity.Code, StringComparer.Ordinal)
            .Select(activity => activity.Code)
            .ToList();

        result.CriticalActivitiesCount = result.CriticalPath.Count;

        if (persistLegacyFields)
        {
            await _activityRepository.SaveChangesAsync();
        }

        return result;
    }

    private static int ToLegacyWorkingDays(
        decimal workingMinutes,
        ProjectCalendar calendar)
    {
        decimal minutesPerDay = calendar.WorkingHoursPerDay * 60m;
        if (minutesPerDay <= 0m)
        {
            throw new InvalidOperationException(
                $"Calendar '{calendar.Name}' must define positive working hours per day.");
        }

        decimal days = decimal.Truncate(workingMinutes / minutesPerDay);
        if (days > int.MaxValue || days < int.MinValue)
        {
            throw new InvalidOperationException("The calculated CPM offset exceeds the supported range.");
        }

        return (int)days;
    }

    private static long ToLongMinutes(decimal minutes)
    {
        if (minutes > long.MaxValue || minutes < long.MinValue)
        {
            throw new InvalidOperationException("The calculated CPM float exceeds the supported range.");
        }

        return (long)decimal.Round(minutes, 0, MidpointRounding.AwayFromZero);
    }

    public async Task<List<Activity>> TopologicalSortAsync(Guid projectId)
    {
        List<Activity> activities = await LoadActivities(projectId);
        List<ActivityRelationship> relationships = await LoadRelationships(projectId, activities);
        return BuildTopologicalOrder(activities, relationships);
    }

    private static List<Activity> BuildTopologicalOrder(
        IReadOnlyCollection<Activity> activities,
        IReadOnlyCollection<ActivityRelationship> relationships)
    {
        Dictionary<Guid, Activity> activityMap = activities.ToDictionary(x => x.Id);
        Dictionary<Guid, int> indegree = activities.ToDictionary(x => x.Id, _ => 0);

        Dictionary<Guid, List<ActivityRelationship>> outgoing = relationships
            .Where(x => activityMap.ContainsKey(x.PredecessorId) && activityMap.ContainsKey(x.SuccessorId))
            .GroupBy(x => x.PredecessorId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(x => activityMap[x.SuccessorId].Code, StringComparer.Ordinal)
                    .ToList());

        foreach (ActivityRelationship relationship in relationships)
        {
            if (indegree.ContainsKey(relationship.SuccessorId) &&
                activityMap.ContainsKey(relationship.PredecessorId))
            {
                indegree[relationship.SuccessorId]++;
            }
        }

        var queue = new Queue<Activity>(
            activities
                .Where(x => indegree[x.Id] == 0)
                .OrderBy(x => x.Code, StringComparer.Ordinal));

        var ordered = new List<Activity>(activities.Count);
        while (queue.Count > 0)
        {
            Activity current = queue.Dequeue();
            ordered.Add(current);

            if (!outgoing.TryGetValue(current.Id, out List<ActivityRelationship>? successors))
            {
                continue;
            }

            foreach (ActivityRelationship relationship in successors)
            {
                indegree[relationship.SuccessorId]--;
                if (indegree[relationship.SuccessorId] == 0)
                {
                    queue.Enqueue(activityMap[relationship.SuccessorId]);
                }
            }
        }

        if (ordered.Count != activities.Count)
        {
            throw new InvalidOperationException(
                "CPM calculation failed. Activity network contains cycle.");
        }

        return ordered;
    }

    public async Task ForwardPassAsync(Guid projectId) =>
        _ = await ScheduleProjectAsync(projectId);

    public async Task BackwardPassAsync(Guid projectId) =>
        _ = await ScheduleProjectAsync(projectId);

    public async Task CalculateFloatAsync(Guid projectId) =>
        _ = await ScheduleProjectAsync(projectId);

    public async Task DetectCriticalPathAsync(Guid projectId) =>
        _ = await ScheduleProjectAsync(projectId);
}
