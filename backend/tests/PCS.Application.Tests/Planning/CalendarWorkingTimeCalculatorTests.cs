using System.Text.Json;
using PCS.Application.Planning.Services;
using PCS.Domain.Entities.Planning;

namespace PCS.Application.Tests.Planning;

public sealed class CalendarWorkingTimeCalculatorTests
{
    [Fact]
    public void AddWorkingHours_SkipsWeekendAndNonWorkingIntervals()
    {
        var calculator = new CalendarWorkingTimeCalculator(CreateCalendar());
        var start = Utc(2026, 12, 4, 14); // Friday 14:00 UTC

        DateTimeOffset finish = calculator.AddWorkingHours(start, 4m);

        Assert.Equal(Utc(2026, 12, 7, 10), finish); // Monday 10:00
    }

    [Fact]
    public void AddWorkingHours_ConsumesSplitShiftsWithoutCountingBreaks()
    {
        var calendar = CreateCalendar();
        SetWeekdayIntervals(calendar, 1, 5,
        [
            new(8m, 12m, 0),
            new(13m, 17m, 0)
        ]);
        var calculator = new CalendarWorkingTimeCalculator(calendar);

        DateTimeOffset finish = calculator.AddWorkingHours(Utc(2026, 12, 7, 11), 2m);

        Assert.Equal(Utc(2026, 12, 7, 14), finish);
    }

    [Fact]
    public void AddWorkingHours_SupportsOvernightShift()
    {
        var calendar = CreateCalendar();
        SetWeekdayIntervals(calendar, 1, 5, [new(22m, 6m, 1)]);
        var calculator = new CalendarWorkingTimeCalculator(calendar);

        DateTimeOffset finish = calculator.AddWorkingHours(Utc(2026, 12, 7, 22), 8m);

        Assert.Equal(Utc(2026, 12, 8, 6), finish);
    }

    [Fact]
    public void DateException_OverridesRecurringWeekday()
    {
        var calendar = CreateCalendar();
        calendar.Days.Add(new ProjectCalendarDay
        {
            Id = Guid.NewGuid(),
            ExceptionDate = new DateOnly(2026, 12, 7),
            IsWorkingDay = false,
            IntervalsJson = "[]"
        });
        var calculator = new CalendarWorkingTimeCalculator(calendar);

        DateTimeOffset normalized = calculator.NormalizeForward(Utc(2026, 12, 7, 9));

        Assert.Equal(Utc(2026, 12, 8, 8), normalized);
    }

    [Fact]
    public void WorkingHoursBetween_ExcludesWeekend()
    {
        var calculator = new CalendarWorkingTimeCalculator(CreateCalendar());

        decimal hours = calculator.WorkingHoursBetween(
            Utc(2026, 12, 4, 14),
            Utc(2026, 12, 7, 10));

        Assert.Equal(4m, hours);
    }

    [Fact]
    public void AddAndSubtractWorkingHours_AreInverseAtIntervalBoundaries()
    {
        var calculator = new CalendarWorkingTimeCalculator(CreateCalendar());
        var start = Utc(2026, 12, 7, 8);

        DateTimeOffset finish = calculator.AddWorkingHours(start, 8m);
        DateTimeOffset restored = calculator.SubtractWorkingHours(finish, 8m);

        Assert.Equal(Utc(2026, 12, 7, 16), finish);
        Assert.Equal(start, restored);
    }

    [Fact]
    public void WorkingHoursBetween_UsesCalendarTimeZoneAcrossSpringDstTransition()
    {
        var calendar = CreateCalendar();
        calendar.TimeZoneId = "Europe/Berlin";
        calendar.Days.Add(new ProjectCalendarDay
        {
            Id = Guid.NewGuid(),
            ExceptionDate = new DateOnly(2026, 3, 29),
            IsWorkingDay = true,
            IntervalsJson = JsonSerializer.Serialize(new[] { new Interval(1m, 4m, 0) })
        });
        var calculator = new CalendarWorkingTimeCalculator(calendar);

        decimal hours = calculator.WorkingHoursBetween(
            new DateTimeOffset(2026, 3, 29, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 3, 29, 2, 0, 0, TimeSpan.Zero));

        Assert.Equal(2m, hours);
    }

    [Fact]
    public void WorkingHoursBetween_UsesDeterministicOffsetsAcrossFallDstTransition()
    {
        var calendar = CreateCalendar();
        calendar.TimeZoneId = "Europe/Berlin";
        calendar.Days.Add(new ProjectCalendarDay
        {
            Id = Guid.NewGuid(),
            ExceptionDate = new DateOnly(2026, 10, 25),
            IsWorkingDay = true,
            IntervalsJson = JsonSerializer.Serialize(new[] { new Interval(2m, 3m, 0) })
        });
        var calculator = new CalendarWorkingTimeCalculator(calendar);

        decimal hours = calculator.WorkingHoursBetween(
            new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 10, 25, 2, 0, 0, TimeSpan.Zero));

        Assert.Equal(2m, hours);
    }

    [Fact]
    public void Constructor_RejectsMissingRecurringWeekdayDefinitions()
    {
        var calendar = CreateCalendar();
        calendar.Days.Remove(calendar.Days.First());

        Assert.Throws<ArgumentException>(() => new CalendarWorkingTimeCalculator(calendar));
    }

    private static ProjectCalendar CreateCalendar()
    {
        var calendar = new ProjectCalendar
        {
            Id = Guid.NewGuid(),
            ProjectId = Guid.NewGuid(),
            Name = "Test",
            TimeZoneId = "UTC",
            WorkingDaysPerWeek = 5,
            WorkingHoursPerDay = 8m
        };

        for (int day = 0; day <= 6; day++)
        {
            bool working = day is >= 1 and <= 5;
            calendar.Days.Add(new ProjectCalendarDay
            {
                Id = Guid.NewGuid(),
                CalendarId = calendar.Id,
                DayOfWeek = day,
                IsWorkingDay = working,
                IntervalsJson = working
                    ? JsonSerializer.Serialize(new[] { new Interval(8m, 16m, 0) })
                    : "[]"
            });
        }

        return calendar;
    }

    private static void SetWeekdayIntervals(
        ProjectCalendar calendar,
        int firstDay,
        int lastDay,
        IReadOnlyList<Interval> intervals)
    {
        string json = JsonSerializer.Serialize(intervals);
        foreach (var day in calendar.Days.Where(x =>
                     x.DayOfWeek >= firstDay && x.DayOfWeek <= lastDay))
        {
            day.IntervalsJson = json;
        }
    }

    private static DateTimeOffset Utc(int year, int month, int day, int hour) =>
        new(year, month, day, hour, 0, 0, TimeSpan.Zero);

    private sealed record Interval(decimal StartHour, decimal EndHour, int EndDayOffset);
}
