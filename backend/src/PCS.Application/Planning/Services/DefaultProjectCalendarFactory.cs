using System.Text.Json;
using PCS.Application.Planning.DTOs;
using PCS.Domain.Entities;
using PCS.Domain.Entities.Planning;

namespace PCS.Application.Planning.Services;

/// <summary>
/// Creates the explicit initial calendar for a new project. The default is
/// Monday-Friday, eight working hours per day, with a one-hour lunch break.
/// Projects can replace or customize this calendar through the calendar API.
/// </summary>
public static class DefaultProjectCalendarFactory
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static ProjectCalendar Create(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var calendar = new ProjectCalendar
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            Project = project,
            Name = "Standard Project Calendar",
            TimeZoneId = "UTC",
            WorkingDaysPerWeek = 5,
            WorkingHoursPerDay = 8m,
            SaturdayWorking = false,
            SundayWorking = false,
            MondayWorking = true,
            TuesdayWorking = true,
            WednesdayWorking = true,
            ThursdayWorking = true,
            FridayWorking = true,
            WorkStart = new TimeOnly(8, 0),
            WorkFinish = new TimeOnly(17, 0),
            IsDefault = true,
            IsActive = true
        };

        string workingIntervals = JsonSerializer.Serialize(
            new[]
            {
                new CalendarWorkingIntervalDto
                {
                    StartHour = 8m,
                    EndHour = 12m,
                    EndDayOffset = 0
                },
                new CalendarWorkingIntervalDto
                {
                    StartHour = 13m,
                    EndHour = 17m,
                    EndDayOffset = 0
                }
            },
            JsonOptions);

        for (int dayOfWeek = 0; dayOfWeek <= 6; dayOfWeek++)
        {
            bool isWorkingDay = dayOfWeek is >= 1 and <= 5;
            calendar.Days.Add(new ProjectCalendarDay
            {
                Id = Guid.NewGuid(),
                CalendarId = calendar.Id,
                Calendar = calendar,
                DayOfWeek = dayOfWeek,
                IsWorkingDay = isWorkingDay,
                IntervalsJson = isWorkingDay ? workingIntervals : "[]"
            });
        }

        return calendar;
    }
}
