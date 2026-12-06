using System.Text.Json;
using PCS.Application.Planning.DTOs;
using PCS.Application.Planning.Services;
using PCS.Domain.Entities.Planning;

namespace PCS.Application.Tests.Planning;

public sealed class CalendarWorkingTimeCalculatorTests
{
    [Fact]
    public void AddWorkingDays_ConsumesSplitShiftIntervals()
    {
        var calendar = CreateCalendar();
        var calculator = new CalendarWorkingTimeCalculator();
        var start = LocalInstant(2026, 12, 7, 8, 0, 1);

        DateTimeOffset finish = calculator.AddWorkingDays(calendar, start, 1m);

        Assert.Equal(LocalInstant(2026, 12, 7, 17, 0, 1), finish);
    }

    [Fact]
    public void AddWorkingMinutes_SkipsWeekendAndContinuesOnNextWorkingDay()
    {
        var calendar = CreateCalendar();
        var calculator = new CalendarWorkingTimeCalculator();
        var start = LocalInstant(2026, 12, 4, 16, 0, 1);

        DateTimeOffset finish = calculator.AddWorkingMinutes(calendar, start, 120m);

        Assert.Equal(LocalInstant(2026, 12, 7, 9, 0, 1), finish);
    }

    [Fact]
    public void DateException_OverridesRecurringWorkingWeek()
    {
        var calendar = CreateCalendar();
        calendar.Days.Add(new ProjectCalendarDay
        {
            Id = Guid.NewGuid(),
            CalendarId = calendar.Id,
            ExceptionDate = new DateOnly(2026, 12, 7),
            IsWorkingDay = false,
            IntervalsJson = "[]"
        });
        var calculator = new CalendarWorkingTimeCalculator();
        var start = LocalInstant(2026, 12, 4, 8, 0, 1);

        DateTimeOffset finish = calculator.AddWorkingMinutes(calendar, start, 540m);

        Assert.Equal(LocalInstant(2026, 12, 8, 9, 0, 1), finish);
    }

    [Fact]
    public void AddWorkingDays_SupportsOvernightShift()
    {
        var calendar = CreateCalendar(
            timeZoneId: "Europe/Berlin",
            workingDays: Enumerable.Range(0, 7).ToHashSet(),
            intervals: [new CalendarWorkingIntervalDto
            {
                StartHour = 22m,
                EndHour = 6m,
                EndDayOffset = 1
            }]);
        var calculator = new CalendarWorkingTimeCalculator();
        var start = LocalInstant(2026, 12, 6, 22, 0, 1);

        DateTimeOffset finish = calculator.AddWorkingDays(calendar, start, 1m);

        Assert.Equal(LocalInstant(2026, 12, 7, 6, 0, 1), finish);
        Assert.Equal(480m, calculator.GetWorkingMinutesBetween(calendar, start, finish));
    }

    [Fact]
    public void WorkingIntervals_ExcludeSpringForwardGap()
    {
        var calendar = CreateCalendar(
            timeZoneId: "Europe/Berlin",
            workingDays: Enumerable.Range(0, 7).ToHashSet(),
            intervals: [new CalendarWorkingIntervalDto
            {
                StartHour = 1m,
                EndHour = 4m
            }]);
        var calculator = new CalendarWorkingTimeCalculator();
        var start = LocalInstant(2026, 3, 29, 1, 0, 1);
        var finish = LocalInstant(2026, 3, 29, 4, 0, 2);

        Assert.Equal(120m, calculator.GetWorkingMinutesBetween(calendar, start, finish));
    }

    [Fact]
    public void WorkingIntervals_IncludeRepeatedFallBackHour()
    {
        var calendar = CreateCalendar(
            timeZoneId: "Europe/Berlin",
            workingDays: Enumerable.Range(0, 7).ToHashSet(),
            intervals: [new CalendarWorkingIntervalDto
            {
                StartHour = 1m,
                EndHour = 4m
            }]);
        var calculator = new CalendarWorkingTimeCalculator();
        var start = LocalInstant(2026, 10, 25, 1, 0, 2);
        var finish = LocalInstant(2026, 10, 25, 4, 0, 1);

        Assert.Equal(240m, calculator.GetWorkingMinutesBetween(calendar, start, finish));
    }

    [Fact]
    public void LegacyCalendar_UsesExistingWeekdayAndShiftFieldsWhenNoDayRowsExist()
    {
        var calendar = new ProjectCalendar
        {
            Id = Guid.NewGuid(),
            Name = "Legacy",
            TimeZoneId = "Europe/Berlin",
            WorkingHoursPerDay = 8m,
            MondayWorking = true,
            WorkStart = new TimeOnly(8, 0),
            WorkFinish = new TimeOnly(17, 0)
        };
        var calculator = new CalendarWorkingTimeCalculator();
        var start = LocalInstant(2026, 12, 7, 8, 0, 1);

        DateTimeOffset finish = calculator.AddWorkingDays(calendar, start, 1m);

        // Legacy calendars do not preserve split-shift breaks. Their
        // WorkingHoursPerDay value is authoritative for duration arithmetic.
        Assert.Equal(LocalInstant(2026, 12, 7, 16, 0, 1), finish);
    }

    [Fact]
    public void SubtractWorkingMinutes_PreservesAnExactWorkingIntervalStartForZeroDuration()
    {
        var calendar = CreateCalendar();
        var calculator = new CalendarWorkingTimeCalculator();
        var start = LocalInstant(2026, 12, 7, 8, 0, 1);

        DateTimeOffset result = calculator.SubtractWorkingMinutes(calendar, start, 0m);

        Assert.Equal(start, result);
    }

    [Fact]
    public void SubtractWorkingDays_TraversesSplitShiftsInReverse()
    {
        var calendar = CreateCalendar();
        var calculator = new CalendarWorkingTimeCalculator();
        var finish = LocalInstant(2026, 12, 7, 17, 0, 1);

        DateTimeOffset start = calculator.SubtractWorkingDays(calendar, finish, 1m);

        Assert.Equal(LocalInstant(2026, 12, 7, 8, 0, 1), start);
    }

    private static ProjectCalendar CreateCalendar(
        string timeZoneId = "Europe/Berlin",
        HashSet<int>? workingDays = null,
        IReadOnlyCollection<CalendarWorkingIntervalDto>? intervals = null)
    {
        workingDays ??= [1, 2, 3, 4, 5];
        intervals ??=
        [
            new CalendarWorkingIntervalDto { StartHour = 8m, EndHour = 12m },
            new CalendarWorkingIntervalDto { StartHour = 13m, EndHour = 17m }
        ];

        var calendar = new ProjectCalendar
        {
            Id = Guid.NewGuid(),
            Name = "Test calendar",
            TimeZoneId = timeZoneId,
            WorkingDaysPerWeek = workingDays.Count,
            WorkingHoursPerDay = intervals.Sum(x =>
                x.EndHour + (24m * x.EndDayOffset) - x.StartHour),
            Days = new List<ProjectCalendarDay>()
        };

        for (int day = 0; day < 7; day++)
        {
            bool isWorking = workingDays.Contains(day);
            calendar.Days.Add(new ProjectCalendarDay
            {
                Id = Guid.NewGuid(),
                CalendarId = calendar.Id,
                DayOfWeek = day,
                IsWorkingDay = isWorking,
                IntervalsJson = JsonSerializer.Serialize(
                    isWorking ? intervals : [],
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))
            });
        }

        return calendar;
    }

    private static DateTimeOffset LocalInstant(
        int year,
        int month,
        int day,
        int hour,
        int minute,
        int offsetHours) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(offsetHours));
}
