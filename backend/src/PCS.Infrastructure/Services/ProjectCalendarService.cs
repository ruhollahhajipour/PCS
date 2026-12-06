using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PCS.Application.Common.Interfaces;
using PCS.Application.Planning.DTOs;
using PCS.Application.Planning.Interfaces;
using PCS.Domain.Entities;
using PCS.Domain.Entities.Planning;
using PCS.Infrastructure.Persistence;

namespace PCS.Infrastructure.Services;

public sealed class ProjectCalendarService : IProjectCalendarService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly PCSDbContext _dbContext;
    private readonly ICurrentTenant _currentTenant;
    private readonly IAuditContext? _auditContext;

    public ProjectCalendarService(
        PCSDbContext dbContext,
        ICurrentTenant currentTenant,
        IAuditContext? auditContext = null)
    {
        _dbContext = dbContext;
        _currentTenant = currentTenant;
        _auditContext = auditContext;
    }

    public async Task<IReadOnlyList<ProjectCalendarDto>> GetAllAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        await EnsureProjectExistsAsync(projectId, cancellationToken);

        var calendars = await _dbContext.ProjectCalendars
            .AsNoTracking()
            .Include(x => x.Days)
            .Where(x => x.ProjectId == projectId)
            .OrderByDescending(x => x.IsDefault)
            .ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);

        return calendars.Select(Map).ToList();
    }

    public async Task<ProjectCalendarDto> CreateAsync(
        Guid projectId,
        SaveProjectCalendarDto request,
        CancellationToken cancellationToken = default)
    {
        Validate(request);

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await EnsureProjectExistsAsync(projectId, cancellationToken);

        bool hasDefault = await _dbContext.ProjectCalendars
            .AnyAsync(x => x.ProjectId == projectId && x.IsDefault, cancellationToken);

        bool makeDefault = request.IsDefault || !hasDefault;
        if (makeDefault)
        {
            await ClearDefaultAsync(projectId, null, cancellationToken);
        }

        bool duplicateName = await _dbContext.ProjectCalendars
            .AnyAsync(
                x => x.ProjectId == projectId && x.Name == request.Name.Trim(),
                cancellationToken);

        if (duplicateName)
        {
            throw new InvalidOperationException(
                $"A calendar named '{request.Name.Trim()}' already exists in this project.");
        }

        var calendar = new ProjectCalendar
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            Name = request.Name.Trim(),
            Description = NormalizeOptional(request.Description),
            TimeZoneId = request.TimeZoneId.Trim(),
            IsDefault = makeDefault,
            IsActive = true
        };

        ApplyLegacyWorkingWeek(calendar, request.Days);
        _dbContext.ProjectCalendars.Add(calendar);
        AddCalendarDays(calendar, request.Days);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Map(calendar);
    }

    public async Task<ProjectCalendarDto> UpdateAsync(
        Guid projectId,
        Guid calendarId,
        SaveProjectCalendarDto request,
        CancellationToken cancellationToken = default)
    {
        Validate(request);

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var calendar = await _dbContext.ProjectCalendars
            .SingleOrDefaultAsync(
                x => x.Id == calendarId && x.ProjectId == projectId,
                cancellationToken);

        if (calendar is null)
        {
            throw new KeyNotFoundException("Project calendar was not found.");
        }

        if (calendar.IsDefault && !request.IsDefault)
        {
            throw new InvalidOperationException(
                "A project must retain a default calendar. Set another calendar as default first.");
        }

        bool duplicateName = await _dbContext.ProjectCalendars
            .AnyAsync(
                x => x.ProjectId == projectId &&
                     x.Id != calendarId &&
                     x.Name == request.Name.Trim(),
                cancellationToken);

        if (duplicateName)
        {
            throw new InvalidOperationException(
                $"A calendar named '{request.Name.Trim()}' already exists in this project.");
        }

        if (request.IsDefault && !calendar.IsDefault)
        {
            await ClearDefaultAsync(projectId, calendarId, cancellationToken);
        }

        calendar.Name = request.Name.Trim();
        calendar.Description = NormalizeOptional(request.Description);
        calendar.TimeZoneId = request.TimeZoneId.Trim();
        calendar.IsDefault = request.IsDefault;
        ApplyLegacyWorkingWeek(calendar, request.Days);

        DateTime now = DateTime.UtcNow;
        // The parent calendar was already loaded through the tenant-scoped
        // ProjectCalendars query. Scope the child bulk update by that validated ID.
        int previousDayCount = await _dbContext.ProjectCalendarDays
            .IgnoreQueryFilters()
            .CountAsync(x => x.CalendarId == calendarId && !x.IsDeleted, cancellationToken);

        await _dbContext.ProjectCalendarDays
            .IgnoreQueryFilters()
            .Where(x => x.CalendarId == calendarId && !x.IsDeleted)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(x => x.IsDeleted, true)
                    .SetProperty(x => x.DeletedAt, now)
                    .SetProperty(x => x.UpdatedAt, now),
                cancellationToken);

        DetachBulkUpdatedCalendarDays(calendarId, now);

        AddCalendarAuditLog(
            calendarId,
            "Replace",
            previousDayCount,
            request.Days.Count,
            now);

        AddCalendarDays(calendar, request.Days);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Map(calendar);
    }

    public async Task DeleteAsync(
        Guid projectId,
        Guid calendarId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var calendar = await _dbContext.ProjectCalendars
            .SingleOrDefaultAsync(
                x => x.Id == calendarId && x.ProjectId == projectId,
                cancellationToken);

        if (calendar is null)
        {
            throw new KeyNotFoundException("Project calendar was not found.");
        }

        if (calendar.IsDefault)
        {
            throw new InvalidOperationException(
                "The default project calendar cannot be deleted.");
        }

        bool isAssigned = await _dbContext.Activities
            .AnyAsync(
                x => x.ProjectId == projectId && x.CalendarId == calendarId,
                cancellationToken);

        if (isAssigned)
        {
            throw new InvalidOperationException(
                "The calendar is assigned to one or more activities. Reassign those activities before deleting it.");
        }

        DateTime now = DateTime.UtcNow;
        // The parent calendar was already loaded through the tenant-scoped
        // ProjectCalendars query. Scope the child bulk update by that validated ID.
        int previousDayCount = await _dbContext.ProjectCalendarDays
            .IgnoreQueryFilters()
            .CountAsync(x => x.CalendarId == calendarId && !x.IsDeleted, cancellationToken);

        await _dbContext.ProjectCalendarDays
            .IgnoreQueryFilters()
            .Where(x => x.CalendarId == calendarId && !x.IsDeleted)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(x => x.IsDeleted, true)
                    .SetProperty(x => x.DeletedAt, now)
                    .SetProperty(x => x.UpdatedAt, now),
                cancellationToken);

        DetachBulkUpdatedCalendarDays(calendarId, now);

        calendar.IsDeleted = true;
        calendar.DeletedAt = now;
        calendar.UpdatedAt = now;

        AddCalendarAuditLog(calendarId, "Delete", previousDayCount, 0, now);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SetActivityCalendarAsync(
        Guid projectId,
        Guid activityId,
        Guid? calendarId,
        CancellationToken cancellationToken = default)
    {
        var activity = await _dbContext.Activities
            .SingleOrDefaultAsync(
                x => x.Id == activityId && x.ProjectId == projectId,
                cancellationToken);

        if (activity is null)
        {
            throw new KeyNotFoundException("Activity was not found in this project.");
        }

        if (calendarId.HasValue)
        {
            bool calendarExists = await _dbContext.ProjectCalendars
                .AnyAsync(
                    x => x.Id == calendarId.Value &&
                         x.ProjectId == projectId &&
                         x.IsActive,
                    cancellationToken);

            if (!calendarExists)
            {
                throw new KeyNotFoundException(
                    "The selected calendar was not found in this project.");
            }
        }

        activity.CalendarId = calendarId;
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private void DetachBulkUpdatedCalendarDays(Guid calendarId, DateTime updatedAt)
    {
        // ExecuteUpdate bypasses EF's change tracker. If calendar days were
        // already tracked by relationship fix-up, their stale state would make
        // SaveChanges issue a second update against the old IsDeleted value.
        // The set-based update is authoritative; synchronize and detach those
        // rows while retaining newly Added replacement rows.
        var existingEntries = _dbContext.ChangeTracker
            .Entries<ProjectCalendarDay>()
            .Where(entry =>
                entry.Entity.CalendarId == calendarId &&
                entry.State != EntityState.Added)
            .ToList();

        foreach (var entry in existingEntries)
        {
            entry.Entity.IsDeleted = true;
            entry.Entity.DeletedAt = updatedAt;
            entry.Entity.UpdatedAt = updatedAt;
            entry.State = EntityState.Detached;
        }
    }

    private void AddCalendarAuditLog(
        Guid calendarId,
        string action,
        int previousDayCount,
        int newDayCount,
        DateTime occurredAt)
    {
        _dbContext.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            CreatedAt = occurredAt,
            UserId = _currentTenant.UserId,
            Username = string.IsNullOrWhiteSpace(_auditContext?.Username)
                ? "system"
                : _auditContext!.Username!,
            CompanyId = _currentTenant.CompanyId,
            Module = "Planning",
            Entity = "ProjectCalendarDay",
            EntityId = calendarId.ToString("D"),
            Action = action,
            OldValues = JsonSerializer.Serialize(new
            {
                activeDefinitions = previousDayCount
            }),
            NewValues = JsonSerializer.Serialize(new
            {
                activeDefinitions = newDayCount
            }),
            IpAddress = _auditContext?.IpAddress,
            UserAgent = _auditContext?.UserAgent,
            CorrelationId = _auditContext?.CorrelationId
        });
    }

    private async Task EnsureProjectExistsAsync(
        Guid projectId,
        CancellationToken cancellationToken)
    {
        bool exists = await _dbContext.Projects
            .AnyAsync(x => x.Id == projectId, cancellationToken);

        if (!exists)
        {
            throw new KeyNotFoundException("Project was not found in the current tenant.");
        }
    }

    private async Task ClearDefaultAsync(
        Guid projectId,
        Guid? exceptCalendarId,
        CancellationToken cancellationToken)
    {
        var query = _dbContext.ProjectCalendars
            .Where(x => x.ProjectId == projectId && x.IsDefault);

        if (exceptCalendarId.HasValue)
        {
            query = query.Where(x => x.Id != exceptCalendarId.Value);
        }

        await query.ExecuteUpdateAsync(
            setters => setters.SetProperty(x => x.IsDefault, false),
            cancellationToken);
    }

    private void AddCalendarDays(
        ProjectCalendar calendar,
        IEnumerable<ProjectCalendarDayDto> days)
    {
        foreach (var day in days)
        {
            var entity = new ProjectCalendarDay
            {
                Id = Guid.NewGuid(),
                CalendarId = calendar.Id,
                Calendar = calendar,
                DayOfWeek = day.DayOfWeek,
                ExceptionDate = day.ExceptionDate,
                IsWorkingDay = day.IsWorkingDay,
                Name = NormalizeOptional(day.Name),
                IntervalsJson = JsonSerializer.Serialize(
                    day.IsWorkingDay ? day.Intervals : [],
                    JsonOptions)
            };

            // The parent is already tracked during UpdateAsync. Explicitly
            // adding the dependent prevents EF from treating a client-generated
            // GUID key as an existing row during navigation fix-up.
            _dbContext.ProjectCalendarDays.Add(entity);
            calendar.Days.Add(entity);
        }
    }

    private static void ApplyLegacyWorkingWeek(
        ProjectCalendar calendar,
        IReadOnlyCollection<ProjectCalendarDayDto> days)
    {
        var weekly = days
            .Where(x => x.DayOfWeek.HasValue)
            .OrderBy(x => x.DayOfWeek)
            .ToList();

        var workingDays = weekly
            .Where(x => x.IsWorkingDay)
            .ToList();

        calendar.WorkingDaysPerWeek = workingDays.Count;
        calendar.WorkingHoursPerDay = workingDays.Count == 0
            ? 0m
            : workingDays.Average(x => x.Intervals.Sum(IntervalHours));

        calendar.SundayWorking = IsWorking(weekly, 0);
        calendar.MondayWorking = IsWorking(weekly, 1);
        calendar.TuesdayWorking = IsWorking(weekly, 2);
        calendar.WednesdayWorking = IsWorking(weekly, 3);
        calendar.ThursdayWorking = IsWorking(weekly, 4);
        calendar.FridayWorking = IsWorking(weekly, 5);
        calendar.SaturdayWorking = IsWorking(weekly, 6);

        var firstInterval = workingDays
            .SelectMany(x => x.Intervals)
            .OrderBy(x => x.StartHour)
            .FirstOrDefault();

        if (firstInterval is not null)
        {
            calendar.WorkStart = ToTimeOnly(firstInterval.StartHour);
            calendar.WorkFinish = ToTimeOnly(firstInterval.EndHour);
        }
        else
        {
            calendar.WorkStart = null;
            calendar.WorkFinish = null;
        }
    }

    private static bool IsWorking(
        IEnumerable<ProjectCalendarDayDto> days,
        int dayOfWeek) =>
        days.Single(x => x.DayOfWeek == dayOfWeek).IsWorkingDay;

    private static decimal IntervalHours(CalendarWorkingIntervalDto interval)
    {
        decimal end = interval.EndHour + (24m * interval.EndDayOffset);
        return end - interval.StartHour;
    }

    private static TimeOnly ToTimeOnly(decimal hour)
    {
        long ticks = (long)decimal.Round(
            hour * TimeSpan.TicksPerHour,
            0,
            MidpointRounding.AwayFromZero);

        return TimeOnly.FromTimeSpan(TimeSpan.FromTicks(ticks));
    }

    private static ProjectCalendarDto Map(ProjectCalendar calendar)
    {
        return new ProjectCalendarDto
        {
            Id = calendar.Id,
            Name = calendar.Name,
            Description = calendar.Description,
            TimeZoneId = calendar.TimeZoneId,
            IsDefault = calendar.IsDefault,
            IsActive = calendar.IsActive,
            WorkingDaysPerWeek = calendar.WorkingDaysPerWeek,
            WorkingHoursPerDay = calendar.WorkingHoursPerDay,
            Days = calendar.Days
                .Where(x => !x.IsDeleted)
                .OrderBy(x => x.DayOfWeek ?? 7)
                .ThenBy(x => x.ExceptionDate)
                .Select(x => new ProjectCalendarDayDto
                {
                    DayOfWeek = x.DayOfWeek,
                    ExceptionDate = x.ExceptionDate,
                    IsWorkingDay = x.IsWorkingDay,
                    Name = x.Name,
                    Intervals = JsonSerializer.Deserialize<List<CalendarWorkingIntervalDto>>(
                        x.IntervalsJson,
                        JsonOptions) ?? []
                })
                .ToList()
        };
    }

    private static void Validate(SaveProjectCalendarDto request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200)
        {
            throw new ArgumentException("Calendar name is required and must be at most 200 characters.");
        }

        if (string.IsNullOrWhiteSpace(request.TimeZoneId) || request.TimeZoneId.Trim().Length > 100)
        {
            throw new ArgumentException("A valid time-zone identifier is required.");
        }

        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZoneId.Trim());
        }
        catch (TimeZoneNotFoundException)
        {
            throw new ArgumentException($"Unknown time-zone identifier '{request.TimeZoneId}'.");
        }
        catch (InvalidTimeZoneException)
        {
            throw new ArgumentException($"Invalid time-zone identifier '{request.TimeZoneId}'.");
        }

        if (request.Days is null || request.Days.Any(x => x is null))
        {
            throw new ArgumentException("Calendar day definitions are required and cannot contain null rows.");
        }

        if (request.Days.Any(x => x.Intervals is null))
        {
            throw new ArgumentException("Working interval collections cannot be null.");
        }

        var weekly = request.Days.Where(x => x.DayOfWeek.HasValue).ToList();
        if (weekly.Count != 7 ||
            weekly.Select(x => x.DayOfWeek!.Value).Distinct().Count() != 7 ||
            weekly.Any(x => x.DayOfWeek is < 0 or > 6))
        {
            throw new ArgumentException(
                "A calendar must define each recurring weekday exactly once (Sunday=0 through Saturday=6).");
        }

        if (weekly.All(x => !x.IsWorkingDay))
        {
            throw new ArgumentException("A project calendar must contain at least one working weekday.");
        }

        var exceptions = request.Days.Where(x => x.ExceptionDate.HasValue).ToList();
        if (request.Days.Any(x => x.DayOfWeek.HasValue == x.ExceptionDate.HasValue))
        {
            throw new ArgumentException(
                "Each calendar day row must define either DayOfWeek or ExceptionDate, but not both.");
        }

        if (exceptions.Select(x => x.ExceptionDate).Distinct().Count() != exceptions.Count)
        {
            throw new ArgumentException("Calendar exception dates must be unique.");
        }

        foreach (var day in request.Days)
        {
            if (!day.IsWorkingDay)
            {
                if (day.Intervals.Count > 0)
                {
                    throw new ArgumentException(
                        "Non-working calendar days cannot contain working intervals.");
                }

                continue;
            }

            if (day.Intervals.Count == 0)
            {
                throw new ArgumentException(
                    "Every working calendar day must contain at least one working interval.");
            }

            var intervals = day.Intervals
                .OrderBy(x => x.StartHour)
                .ToList();

            if (intervals.Any(x =>
                    x.StartHour < 0m ||
                    x.StartHour >= 24m ||
                    x.EndHour < 0m ||
                    x.EndHour >= 24m ||
                    x.EndDayOffset is < 0 or > 1 ||
                    IntervalHours(x) <= 0m ||
                    IntervalHours(x) > 24m ||
                    (x.EndDayOffset == 0 && x.EndHour <= x.StartHour)))
            {
                throw new ArgumentException(
                    "Working intervals must be positive, no longer than 24 hours, and use a valid end-day offset.");
            }

            if (intervals.Count > 1 && intervals.Any(x => x.EndDayOffset == 1))
            {
                throw new ArgumentException(
                    "An overnight interval must be the only interval defined for that day.");
            }

            for (int index = 1; index < intervals.Count; index++)
            {
                if (intervals[index].StartHour < intervals[index - 1].EndHour)
                {
                    throw new ArgumentException(
                        "Working intervals on the same day cannot overlap.");
                }
            }
        }
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
