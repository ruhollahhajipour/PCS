using Microsoft.EntityFrameworkCore;
using PCS.Application.Planning.Interfaces;
using PCS.Domain.Entities.Planning;
using PCS.Infrastructure.Persistence;

namespace PCS.Infrastructure.Repositories;

public sealed class ProjectCalendarRepository : IProjectCalendarRepository
{
    private readonly PCSDbContext _context;

    public ProjectCalendarRepository(PCSDbContext context)
    {
        _context = context;
    }

    public Task<List<ProjectCalendar>> GetProjectCalendarsAsync(Guid projectId)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("ProjectId is required.", nameof(projectId));
        }

        return _context.ProjectCalendars
            .AsNoTracking()
            .Include(calendar => calendar.Project)
            .Include(calendar => calendar.Days)
            .Where(calendar => calendar.ProjectId == projectId && calendar.IsActive)
            .OrderByDescending(calendar => calendar.IsDefault)
            .ThenBy(calendar => calendar.Name)
            .ToListAsync();
    }
}
