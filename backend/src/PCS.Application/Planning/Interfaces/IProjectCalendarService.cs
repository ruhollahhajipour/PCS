using PCS.Application.Planning.DTOs;

namespace PCS.Application.Planning.Interfaces;

public interface IProjectCalendarService
{
    Task<IReadOnlyList<ProjectCalendarDto>> GetAllAsync(
        Guid projectId,
        CancellationToken cancellationToken = default);

    Task<ProjectCalendarDto> CreateAsync(
        Guid projectId,
        SaveProjectCalendarDto request,
        CancellationToken cancellationToken = default);

    Task<ProjectCalendarDto> UpdateAsync(
        Guid projectId,
        Guid calendarId,
        SaveProjectCalendarDto request,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        Guid projectId,
        Guid calendarId,
        CancellationToken cancellationToken = default);

    Task SetActivityCalendarAsync(
        Guid projectId,
        Guid activityId,
        Guid? calendarId,
        CancellationToken cancellationToken = default);
}
