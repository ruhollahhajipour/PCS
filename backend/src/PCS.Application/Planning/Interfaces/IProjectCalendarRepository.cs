using PCS.Domain.Entities.Planning;

namespace PCS.Application.Planning.Interfaces;

public interface IProjectCalendarRepository
{
    Task<List<ProjectCalendar>> GetActiveProjectCalendarsAsync(Guid projectId);
}
