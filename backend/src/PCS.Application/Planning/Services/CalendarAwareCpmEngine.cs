using PCS.Application.Planning.DTOs;
using PCS.Domain.Entities.Planning;

namespace PCS.Application.Planning.Services;

/// <summary>
/// Pure date/time CPM calculation using each activity's resolved project calendar.
/// It does not persist results or access infrastructure.
/// </summary>
public sealed class CalendarAwareCpmEngine
{
    private const decimal CriticalFloatToleranceHours = 0.0001m;

    public CalendarCpmResultDto Schedule(
        Guid projectId,
        DateTimeOffset projectStart,
        IReadOnlyCollection<Activity> activities,
        IReadOnlyCollection<ActivityRelationship> relationships,
        IReadOnlyCollection<ProjectCalendar> calendars)
    {
        ArgumentNullException.ThrowIfNull(activities);
        ArgumentNullException.ThrowIfNull(relationships);
        ArgumentNullException.ThrowIfNull(calendars);

        IReadOnlyList<ActivityRelationship> activeRelationships =
            CpmNetworkValidator.Validate(projectId, activities, relationships);

        var calendarMap = calendars
            .Where(x => !x.IsDeleted && x.IsActive && x.ProjectId == projectId)
            .ToDictionary(x => x.Id);

        var defaults = calendarMap.Values.Where(x => x.IsDefault).ToList();
        if (defaults.Count != 1)
        {
            throw new InvalidOperationException(
                $"Project '{projectId}' must have exactly one active default calendar.");
        }

        ProjectCalendar defaultCalendar = defaults[0];
        var calculators = calendarMap.Values.ToDictionary(
            x => x.Id,
            x => new CalendarWorkingTimeCalculator(x));

        var activityCalendars = new Dictionary<Guid, ProjectCalendar>();
        var durations = new Dictionary<Guid, decimal>();

        foreach (var activity in activities)
        {
            Guid calendarId = activity.CalendarId ?? defaultCalendar.Id;
            if (!calendarMap.TryGetValue(calendarId, out ProjectCalendar? calendar))
            {
                throw new InvalidOperationException(
                    $"Activity '{activity.Code}' references a missing, inactive, or foreign project calendar.");
            }

            if (activity.Duration < 0)
            {
                throw new InvalidOperationException(
                    $"Activity '{activity.Code}' has a negative duration.");
            }

            if (!string.Equals(activity.ConstraintType, "ASAP", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(activity.ConstraintType, "None", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException(
                    $"Calendar-aware CPM does not yet support constraint type '{activity.ConstraintType}' on activity '{activity.Code}'.");
            }

            activityCalendars.Add(activity.Id, calendar);
            durations.Add(
                activity.Id,
                activity.IsMilestone ? 0m : activity.Duration * calendar.WorkingHoursPerDay);
        }

        var ordered = TopologicalOrder(activities, activeRelationships);
        var activityMap = activities.ToDictionary(x => x.Id);
        var incoming = activeRelationships
            .GroupBy(x => x.SuccessorId)
            .ToDictionary(x => x.Key, x => x.OrderBy(y => activityMap[y.PredecessorId].Code, StringComparer.Ordinal).ToList());
        var outgoing = activeRelationships
            .GroupBy(x => x.PredecessorId)
            .ToDictionary(x => x.Key, x => x.OrderBy(y => activityMap[y.SuccessorId].Code, StringComparer.Ordinal).ToList());

        var earlyStart = new Dictionary<Guid, DateTimeOffset>();
        var earlyFinish = new Dictionary<Guid, DateTimeOffset>();
        DateTimeOffset projectStartUtc = projectStart.ToUniversalTime();
        var lagCalculator = calculators[defaultCalendar.Id];

        foreach (var activity in ordered)
        {
            var activityCalendar = activityCalendars[activity.Id];
            var calculator = calculators[activityCalendar.Id];
            DateTimeOffset start;

            DateTimeOffset projectBound = calculator.NormalizeForward(projectStartUtc);
            if (!incoming.TryGetValue(activity.Id, out var predecessors))
            {
                start = projectBound;
            }
            else
            {
                DateTimeOffset? earliest = null;
                foreach (var relationship in predecessors)
                {
                    Activity predecessor = activityMap[relationship.PredecessorId];
                    DateTimeOffset candidate = EarliestStartConstraint(
                        relationship,
                        predecessor,
                        activity,
                        activityCalendars[predecessor.Id],
                        activityCalendar,
                        calculators[activityCalendars[predecessor.Id].Id],
                        calculator,
                        lagCalculator,
                        earlyStart,
                        earlyFinish,
                        durations[activity.Id]);

                    if (earliest is null || candidate > earliest.Value)
                    {
                        earliest = candidate;
                    }
                }

                // No activity may be scheduled before the normalized project start,
                // including SF/FF networks whose inverse duration arithmetic can
                // otherwise produce an earlier candidate.
                DateTimeOffset constrainedStart = earliest is null || earliest.Value < projectBound
                    ? projectBound
                    : earliest.Value;
                start = calculator.NormalizeForward(constrainedStart);
            }

            earlyStart[activity.Id] = start;
            earlyFinish[activity.Id] = calculator.AddWorkingHours(start, durations[activity.Id]);
        }

        DateTimeOffset projectFinishUtc = earlyFinish.Count == 0
            ? lagCalculator.NormalizeForward(projectStartUtc)
            : earlyFinish.Values.Max();

        var lateStart = new Dictionary<Guid, DateTimeOffset>();
        var lateFinish = new Dictionary<Guid, DateTimeOffset>();

        foreach (var activity in ordered.AsEnumerable().Reverse())
        {
            var activityCalendar = activityCalendars[activity.Id];
            var calculator = calculators[activityCalendar.Id];
            DateTimeOffset latestFinish;

            if (!outgoing.TryGetValue(activity.Id, out var successors))
            {
                latestFinish = calculator.NormalizeBackward(projectFinishUtc);
            }
            else
            {
                DateTimeOffset? latest = null;
                foreach (var relationship in successors)
                {
                    Activity successor = activityMap[relationship.SuccessorId];
                    DateTimeOffset candidate = LatestFinishConstraint(
                        relationship,
                        activity,
                        successor,
                        activityCalendar,
                        activityCalendars[successor.Id],
                        calculator,
                        calculators[activityCalendars[successor.Id].Id],
                        lagCalculator,
                        lateStart,
                        lateFinish,
                        durations[activity.Id]);

                    if (latest is null || candidate < latest.Value)
                    {
                        latest = candidate;
                    }
                }

                DateTimeOffset projectBound = calculator.NormalizeBackward(projectFinishUtc);
                latestFinish = calculator.NormalizeBackward(
                    latest is null || latest.Value > projectBound
                        ? projectBound
                        : latest.Value);
            }

            lateFinish[activity.Id] = latestFinish;
            lateStart[activity.Id] = calculator.SubtractWorkingHours(
                latestFinish,
                durations[activity.Id]);
        }

        var result = new CalendarCpmResultDto
        {
            ProjectId = projectId,
            ProjectStartUtc = lagCalculator.NormalizeForward(projectStartUtc),
            ProjectFinishUtc = projectFinishUtc,
            ProjectDurationWorkingHours = lagCalculator.WorkingHoursBetween(
                lagCalculator.NormalizeForward(projectStartUtc),
                projectFinishUtc),
            TotalActivities = activities.Count
        };

        foreach (var activity in activities)
        {
            var calculator = calculators[activityCalendars[activity.Id].Id];
            decimal totalFloat = calculator.WorkingHoursBetween(
                earlyStart[activity.Id],
                lateStart[activity.Id]);

            decimal freeFloat = outgoing.TryGetValue(activity.Id, out var successors)
                ? successors.Min(relationship => CalculateFreeFloat(
                    relationship,
                    earlyStart,
                    earlyFinish,
                    activityMap,
                    lagCalculator))
                : totalFloat;

            bool critical = totalFloat <= CriticalFloatToleranceHours;
            result.Activities.Add(new CalendarCpmActivityDto
            {
                ActivityId = activity.Id,
                Code = activity.Code,
                Name = activity.Name,
                CalendarId = activityCalendars[activity.Id].Id,
                EarlyStartUtc = earlyStart[activity.Id],
                EarlyFinishUtc = earlyFinish[activity.Id],
                LateStartUtc = lateStart[activity.Id],
                LateFinishUtc = lateFinish[activity.Id],
                DurationWorkingHours = durations[activity.Id],
                TotalFloatHours = totalFloat,
                FreeFloatHours = freeFloat,
                IsCritical = critical
            });
        }

        result.Activities = result.Activities
            .OrderBy(x => x.EarlyStartUtc)
            .ThenBy(x => x.Code, StringComparer.Ordinal)
            .ToList();
        result.CriticalPath = result.Activities
            .Where(x => x.IsCritical)
            .Select(x => x.Code)
            .ToList();
        result.CriticalActivitiesCount = result.CriticalPath.Count;
        return result;
    }

    private static DateTimeOffset EarliestStartConstraint(
        ActivityRelationship relationship,
        Activity predecessor,
        Activity successor,
        ProjectCalendar predecessorCalendar,
        ProjectCalendar successorCalendar,
        CalendarWorkingTimeCalculator predecessorCalculator,
        CalendarWorkingTimeCalculator successorCalculator,
        CalendarWorkingTimeCalculator lagCalculator,
        IReadOnlyDictionary<Guid, DateTimeOffset> earlyStart,
        IReadOnlyDictionary<Guid, DateTimeOffset> earlyFinish,
        decimal successorDurationHours)
    {
        int lagDays = relationship.Lag;
        return relationship.Type.Trim().ToUpperInvariant() switch
        {
            "FS" => successorCalculator.NormalizeForward(
                lagCalculator.AddWorkingDays(earlyFinish[predecessor.Id], lagDays)),
            "SS" => successorCalculator.NormalizeForward(
                lagCalculator.AddWorkingDays(earlyStart[predecessor.Id], lagDays)),
            "FF" => successorCalculator.NormalizeForward(
                successorCalculator.SubtractWorkingHours(
                    lagCalculator.AddWorkingDays(earlyFinish[predecessor.Id], lagDays),
                    successorDurationHours)),
            "SF" => successorCalculator.NormalizeForward(
                successorCalculator.SubtractWorkingHours(
                    lagCalculator.AddWorkingDays(earlyStart[predecessor.Id], lagDays),
                    successorDurationHours)),
            _ => throw new InvalidOperationException(
                $"Unsupported relationship type '{relationship.Type}'.")
        };
    }

    private static DateTimeOffset LatestFinishConstraint(
        ActivityRelationship relationship,
        Activity predecessor,
        Activity successor,
        ProjectCalendar predecessorCalendar,
        ProjectCalendar successorCalendar,
        CalendarWorkingTimeCalculator predecessorCalculator,
        CalendarWorkingTimeCalculator successorCalculator,
        CalendarWorkingTimeCalculator lagCalculator,
        IReadOnlyDictionary<Guid, DateTimeOffset> lateStart,
        IReadOnlyDictionary<Guid, DateTimeOffset> lateFinish,
        decimal predecessorDurationHours)
    {
        int lagDays = relationship.Lag;
        return relationship.Type.Trim().ToUpperInvariant() switch
        {
            "FS" => predecessorCalculator.NormalizeBackward(
                lagCalculator.SubtractWorkingDays(lateStart[successor.Id], lagDays)),
            "SS" => predecessorCalculator.AddWorkingHours(
                lagCalculator.SubtractWorkingDays(lateStart[successor.Id], lagDays),
                predecessorDurationHours),
            "FF" => predecessorCalculator.NormalizeBackward(
                lagCalculator.SubtractWorkingDays(lateFinish[successor.Id], lagDays)),
            "SF" => predecessorCalculator.AddWorkingHours(
                lagCalculator.SubtractWorkingDays(lateFinish[successor.Id], lagDays),
                predecessorDurationHours),
            _ => throw new InvalidOperationException(
                $"Unsupported relationship type '{relationship.Type}'.")
        };
    }

    private static decimal CalculateFreeFloat(
        ActivityRelationship relationship,
        IReadOnlyDictionary<Guid, DateTimeOffset> earlyStart,
        IReadOnlyDictionary<Guid, DateTimeOffset> earlyFinish,
        IReadOnlyDictionary<Guid, Activity> activities,
        CalendarWorkingTimeCalculator lagCalculator)
    {
        Activity predecessor = activities[relationship.PredecessorId];
        Activity successor = activities[relationship.SuccessorId];
        DateTimeOffset anchor = relationship.Type.Trim().ToUpperInvariant() switch
        {
            "FS" => lagCalculator.AddWorkingDays(earlyFinish[predecessor.Id], relationship.Lag),
            "SS" => lagCalculator.AddWorkingDays(earlyStart[predecessor.Id], relationship.Lag),
            "FF" => lagCalculator.AddWorkingDays(earlyFinish[predecessor.Id], relationship.Lag),
            "SF" => lagCalculator.AddWorkingDays(earlyStart[predecessor.Id], relationship.Lag),
            _ => throw new InvalidOperationException(
                $"Unsupported relationship type '{relationship.Type}'.")
        };

        DateTimeOffset successorBoundary = relationship.Type.Trim().ToUpperInvariant() switch
        {
            "FS" or "SS" => earlyStart[successor.Id],
            "FF" or "SF" => earlyFinish[successor.Id],
            _ => throw new InvalidOperationException(
                $"Unsupported relationship type '{relationship.Type}'.")
        };

        return lagCalculator.WorkingHoursBetween(anchor, successorBoundary);
    }

    private static List<Activity> TopologicalOrder(
        IReadOnlyCollection<Activity> activities,
        IReadOnlyCollection<ActivityRelationship> relationships)
    {
        var map = activities.ToDictionary(x => x.Id);
        var indegree = activities.ToDictionary(x => x.Id, _ => 0);
        var outgoing = relationships
            .GroupBy(x => x.PredecessorId)
            .ToDictionary(x => x.Key, x => x.OrderBy(y => map[y.SuccessorId].Code, StringComparer.Ordinal).ToList());

        foreach (var relationship in relationships)
        {
            indegree[relationship.SuccessorId]++;
        }

        var queue = new Queue<Activity>(activities
            .Where(x => indegree[x.Id] == 0)
            .OrderBy(x => x.Code, StringComparer.Ordinal));

        var ordered = new List<Activity>(activities.Count);
        while (queue.Count > 0)
        {
            Activity current = queue.Dequeue();
            ordered.Add(current);

            if (!outgoing.TryGetValue(current.Id, out var successors))
            {
                continue;
            }

            foreach (var relationship in successors)
            {
                indegree[relationship.SuccessorId]--;
                if (indegree[relationship.SuccessorId] == 0)
                {
                    queue.Enqueue(map[relationship.SuccessorId]);
                }
            }
        }

        if (ordered.Count != activities.Count)
        {
            throw new InvalidOperationException(
                "Calendar-aware CPM cannot schedule an activity network containing a cycle.");
        }

        return ordered;
    }
}
