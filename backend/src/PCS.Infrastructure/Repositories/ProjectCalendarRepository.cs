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

    public Task<List<ProjectCalendar>> GetActiveProjectCalendarsAsync(Guid projectId)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("ProjectId is required.", nameof(projectId));
        }

        return _context.ProjectCalendars
            .AsNoTracking()
            .Include(x => x.Days.Where(day => !day.IsDeleted))
            .Where(x => x.ProjectId == projectId && x.IsActive && !x.IsDeleted)
            .OrderByDescending(x => x.IsDefault)
            .ThenBy(x => x.Name)
            .ToListAsync();
    }
}
