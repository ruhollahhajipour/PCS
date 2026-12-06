using System.Text.Json;
using PCS.Application.Planning.Services;
using PCS.Domain.Entities.Planning;

namespace PCS.Application.Tests.Planning;

public sealed class CalendarAwareCpmEngineTests
{
    [Fact]
    public void Schedule_UsesWorkingTimeForForwardBackwardPassAndFloat()
    {
        Guid projectId = Guid.NewGuid();
        var calendar = CreateCalendar(projectId, "Default", isDefault: true);
        var first = CreateActivity(projectId, "A", duration: 1);
        var second = CreateActivity(projectId, "B", duration: 1);
        var relationship = Link(first, second, "FS");

        var result = new CalendarAwareCpmEngine().Schedule(
            projectId,
            Utc(2026, 12, 7, 8),
            [first, second],
            [relationship],
            [calendar]);

        var a = result.Activities.Single(x => x.ActivityId == first.Id);
        var b = result.Activities.Single(x => x.ActivityId == second.Id);

        Assert.Equal(Utc(2026, 12, 7, 8), a.EarlyStartUtc);
        Assert.Equal(Utc(2026, 12, 7, 16), a.EarlyFinishUtc);
        Assert.Equal(Utc(2026, 12, 8, 8), b.EarlyStartUtc);
        Assert.Equal(Utc(2026, 12, 8, 16), b.EarlyFinishUtc);
        Assert.Equal(16m, result.ProjectDurationWorkingHours);
        Assert.Equal(0m, a.TotalFloatHours);
        Assert.Equal(0m, b.TotalFloatHours);
        Assert.Equal(new[] { "A", "B" }, result.CriticalPath);
    }

    [Fact]
    public void Schedule_ResolvesActivityOverrideAndUsesItsOwnShift()
    {
        Guid projectId = Guid.NewGuid();
        var projectCalendar = CreateCalendar(projectId, "Project", isDefault: true);
        var activityCalendar = CreateCalendar(projectId, "Night", isDefault: false);
        SetWeekdayIntervals(activityCalendar, 1, 5, [new Interval(9m, 17m, 0)]);

        var first = CreateActivity(projectId, "A", duration: 1);
        var second = CreateActivity(projectId, "B", duration: 1);
        second.CalendarId = activityCalendar.Id;
        var relationship = Link(first, second, "FS");

        var result = new CalendarAwareCpmEngine().Schedule(
            projectId,
            Utc(2026, 12, 7, 8),
            [first, second],
            [relationship],
            [projectCalendar, activityCalendar]);

        var scheduledSecond = result.Activities.Single(x => x.ActivityId == second.Id);
        Assert.Equal(activityCalendar.Id, scheduledSecond.CalendarId);
        Assert.Equal(Utc(2026, 12, 7, 16), scheduledSecond.EarlyStartUtc);
        Assert.Equal(Utc(2026, 12, 8, 16), scheduledSecond.EarlyFinishUtc);
    }

    [Fact]
    public void Schedule_SkipsDateSpecificHoliday()
    {
        Guid projectId = Guid.NewGuid();
        var calendar = CreateCalendar(projectId, "Default", isDefault: true);
        calendar.Days.Add(new ProjectCalendarDay
        {
            Id = Guid.NewGuid(),
            CalendarId = calendar.Id,
            ExceptionDate = new DateOnly(2026, 12, 7),
            IsWorkingDay = false,
            IntervalsJson = "[]"
        });
        var activity = CreateActivity(projectId, "A", duration: 1);

        var result = new CalendarAwareCpmEngine().Schedule(
            projectId,
            Utc(2026, 12, 7, 8),
            [activity],
            [],
            [calendar]);

        var scheduled = Assert.Single(result.Activities);
        Assert.Equal(Utc(2026, 12, 8, 8), scheduled.EarlyStartUtc);
        Assert.Equal(Utc(2026, 12, 8, 16), scheduled.EarlyFinishUtc);
    }

    [Theory]
    [InlineData("FS")]
    [InlineData("SS")]
    [InlineData("FF")]
    [InlineData("SF")]
    public void Schedule_SupportsAllFourRelationshipTypes(string type)
    {
        Guid projectId = Guid.NewGuid();
        var calendar = CreateCalendar(projectId, "Default", isDefault: true);
        var predecessor = CreateActivity(projectId, "A", duration: 2);
        var successor = CreateActivity(projectId, "B", duration: 1);
        var relationship = Link(predecessor, successor, type);

        var result = new CalendarAwareCpmEngine().Schedule(
            projectId,
            Utc(2026, 12, 7, 8),
            [predecessor, successor],
            [relationship],
            [calendar]);

        var a = result.Activities.Single(x => x.ActivityId == predecessor.Id);
        var b = result.Activities.Single(x => x.ActivityId == successor.Id);

        switch (type)
        {
            case "FS":
                Assert.True(b.EarlyStartUtc >= a.EarlyFinishUtc);
                break;
            case "SS":
                Assert.True(b.EarlyStartUtc >= a.EarlyStartUtc);
                break;
            case "FF":
                Assert.True(b.EarlyFinishUtc >= a.EarlyFinishUtc);
                break;
            case "SF":
                Assert.True(b.EarlyFinishUtc >= a.EarlyStartUtc);
                break;
        }
    }

    [Fact]
    public void Schedule_AppliesPositiveWorkingDayLagOnProjectDefaultCalendar()
    {
        Guid projectId = Guid.NewGuid();
        var calendar = CreateCalendar(projectId, "Default", isDefault: true);
        var predecessor = CreateActivity(projectId, "A", duration: 1);
        var successor = CreateActivity(projectId, "B", duration: 1);
        var relationship = Link(predecessor, successor, "FS");
        relationship.Lag = 1;

        var result = new CalendarAwareCpmEngine().Schedule(
            projectId,
            Utc(2026, 12, 7, 8),
            [predecessor, successor],
            [relationship],
            [calendar]);

        var scheduledSuccessor = result.Activities.Single(x => x.ActivityId == successor.Id);
        Assert.Equal(Utc(2026, 12, 9, 8), scheduledSuccessor.EarlyStartUtc);
    }

    [Fact]
    public void Schedule_AppliesNegativeWorkingDayLeadOnProjectDefaultCalendar()
    {
        Guid projectId = Guid.NewGuid();
        var calendar = CreateCalendar(projectId, "Default", isDefault: true);
        var predecessor = CreateActivity(projectId, "A", duration: 1);
        var successor = CreateActivity(projectId, "B", duration: 1);
        var relationship = Link(predecessor, successor, "FS");
        relationship.Lag = -1;

        var result = new CalendarAwareCpmEngine().Schedule(
            projectId,
            Utc(2026, 12, 7, 8),
            [predecessor, successor],
            [relationship],
            [calendar]);

        var scheduledSuccessor = result.Activities.Single(x => x.ActivityId == successor.Id);
        Assert.Equal(Utc(2026, 12, 7, 8), scheduledSuccessor.EarlyStartUtc);
    }

    [Fact]
    public void Schedule_PreservesZeroDurationMilestoneAtProjectStart()
    {
        Guid projectId = Guid.NewGuid();
        var calendar = CreateCalendar(projectId, "Default", isDefault: true);
        var milestone = CreateActivity(projectId, "M-START", duration: 0);
        milestone.IsMilestone = true;

        var result = new CalendarAwareCpmEngine().Schedule(
            projectId,
            Utc(2026, 12, 7, 8),
            [milestone],
            [],
            [calendar]);

        var scheduled = Assert.Single(result.Activities);
        Assert.Equal(Utc(2026, 12, 7, 8), scheduled.EarlyStartUtc);
        Assert.Equal(Utc(2026, 12, 7, 8), scheduled.EarlyFinishUtc);
        Assert.Equal(Utc(2026, 12, 7, 8), scheduled.LateStartUtc);
        Assert.Equal(Utc(2026, 12, 7, 8), scheduled.LateFinishUtc);
        Assert.True(scheduled.IsCritical);
    }

    [Fact]
    public void Schedule_RejectsUnsupportedActivityConstraintInsteadOfIgnoringIt()
    {
        Guid projectId = Guid.NewGuid();
        var calendar = CreateCalendar(projectId, "Default", isDefault: true);
        var activity = CreateActivity(projectId, "A", duration: 1);
        activity.ConstraintType = "MustFinishOn";

        Assert.Throws<NotSupportedException>(() =>
            new CalendarAwareCpmEngine().Schedule(
                projectId,
                Utc(2026, 12, 7, 8),
                [activity],
                [],
                [calendar]));
    }

    [Fact]
    public void Schedule_RejectsActivityCalendarFromAnotherProject()
    {
        Guid projectId = Guid.NewGuid();
        var calendar = CreateCalendar(projectId, "Default", isDefault: true);
        var foreignCalendar = CreateCalendar(Guid.NewGuid(), "Foreign", isDefault: false);
        var activity = CreateActivity(projectId, "A", duration: 1);
        activity.CalendarId = foreignCalendar.Id;

        Assert.Throws<InvalidOperationException>(() =>
            new CalendarAwareCpmEngine().Schedule(
                projectId,
                Utc(2026, 12, 7, 8),
                [activity],
                [],
                [calendar, foreignCalendar]));
    }

    [Fact]
    public void Schedule_RejectsMultipleDefaultCalendars()
    {
        Guid projectId = Guid.NewGuid();
        var first = CreateCalendar(projectId, "Default A", isDefault: true);
        var second = CreateCalendar(projectId, "Default B", isDefault: true);
        var activity = CreateActivity(projectId, "A", duration: 1);

        Assert.Throws<InvalidOperationException>(() =>
            new CalendarAwareCpmEngine().Schedule(
                projectId,
                Utc(2026, 12, 7, 8),
                [activity],
                [],
                [first, second]));
    }

    private static Activity CreateActivity(Guid projectId, string code, int duration) =>
        new()
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            Code = code,
            Name = code,
            Duration = duration,
            ConstraintType = "ASAP"
        };

    private static ActivityRelationship Link(Activity predecessor, Activity successor, string type) =>
        new()
        {
            Id = Guid.NewGuid(),
            PredecessorId = predecessor.Id,
            SuccessorId = successor.Id,
            Predecessor = predecessor,
            Successor = successor,
            Type = type,
            IsActive = true
        };

    private static ProjectCalendar CreateCalendar(Guid projectId, string name, bool isDefault)
    {
        var calendar = new ProjectCalendar
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            Name = name,
            TimeZoneId = "UTC",
            WorkingDaysPerWeek = 5,
            WorkingHoursPerDay = 8m,
            IsDefault = isDefault,
            IsActive = true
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
