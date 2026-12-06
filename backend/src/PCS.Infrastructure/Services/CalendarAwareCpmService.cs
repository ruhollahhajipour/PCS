using PCS.Application.Planning.DTOs;
using PCS.Application.Planning.Interfaces;
using PCS.Application.Planning.Services;

namespace PCS.Infrastructure.Services;

public sealed class CalendarAwareCpmService : ICalendarAwareCpmService
{
    private readonly IActivityRepository _activityRepository;
    private readonly IActivityRelationshipRepository _relationshipRepository;
    private readonly IProjectCalendarRepository _calendarRepository;
    private readonly CalendarAwareCpmEngine _engine;

    public CalendarAwareCpmService(
        IActivityRepository activityRepository,
        IActivityRelationshipRepository relationshipRepository,
        IProjectCalendarRepository calendarRepository,
        CalendarAwareCpmEngine engine)
    {
        _activityRepository = activityRepository;
        _relationshipRepository = relationshipRepository;
        _calendarRepository = calendarRepository;
        _engine = engine;
    }

    public async Task<CalendarCpmResultDto> PreviewAsync(
        Guid projectId,
        DateTimeOffset projectStartUtc,
        CancellationToken cancellationToken = default)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("ProjectId is required.", nameof(projectId));
        }

        if (projectStartUtc == default)
        {
            throw new ArgumentException("A project start instant is required.", nameof(projectStartUtc));
        }

        // All reads use the current DbContext's tenant and soft-delete filters.
        // The engine is pure and only receives this already-authorized project slice.
        var activities = await _activityRepository.GetProjectActivitiesAsync(projectId);
        var relationships = await _relationshipRepository.GetByProjectAsync(projectId);
        var calendars = await _calendarRepository.GetActiveProjectCalendarsAsync(projectId);
        if (calendars.Count == 0)
        {
            throw new KeyNotFoundException(
                "The project or its active calendars were not found in the current tenant.");
        }

        return _engine.Schedule(
            projectId,
            projectStartUtc,
            activities,
            relationships,
            calendars);
    }
}
