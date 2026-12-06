using System.Text.Json;
using PCS.Application.Planning.DTOs;
using PCS.Domain.Entities.Planning;

namespace PCS.Application.Planning.Services;

/// <summary>
/// Converts project-calendar working intervals into UTC instants and performs
/// working-time arithmetic. Calendar definitions are interpreted in their
/// configured time zone; returned instants are always UTC.
/// </summary>
public sealed class CalendarWorkingTimeCalculator
{
    private const int MaxSearchDays = 36_525;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Dictionary<Guid, TimeZoneInfo> _timeZones = [];
    private readonly Dictionary<(Guid CalendarId, DateOnly Date), IReadOnlyList<WorkingInterval>> _intervalCache = [];

    public DateTimeOffset GetFirstWorkingInstant(
        ProjectCalendar calendar,
        DateOnly startDate)
    {
        ArgumentNullException.ThrowIfNull(calendar);

        for (int dayOffset = 0; dayOffset < MaxSearchDays; dayOffset++)
        {
            IReadOnlyList<WorkingInterval> intervals = GetIntervals(calendar, startDate);
            if (intervals.Count > 0)
            {
                return intervals[0].Start;
            }

            startDate = startDate.AddDays(1);
        }

        throw new InvalidOperationException(
            $"Calendar '{calendar.Name}' has no working time within the supported search horizon.");
    }

    public DateTimeOffset NormalizeToNextWorkingTime(
        ProjectCalendar calendar,
        DateTimeOffset instant)
    {
        ArgumentNullException.ThrowIfNull(calendar);

        TimeZoneInfo timeZone = GetTimeZone(calendar);
        DateTimeOffset utcInstant = instant.ToUniversalTime();
        DateOnly date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcInstant, timeZone).DateTime);

        for (int dayOffset = 0; dayOffset < MaxSearchDays; dayOffset++)
        {
            foreach (WorkingInterval interval in GetIntervals(calendar, date))
            {
                if (utcInstant <= interval.Start)
                {
                    return interval.Start;
                }

                if (utcInstant < interval.End)
                {
                    return utcInstant;
                }
            }

            date = date.AddDays(1);
            utcInstant = StartOfUtcDay(date, timeZone);
        }

        throw new InvalidOperationException(
            $"Calendar '{calendar.Name}' has no working time within the supported search horizon.");
    }

    public DateTimeOffset NormalizeToPreviousWorkingTime(
        ProjectCalendar calendar,
        DateTimeOffset instant)
    {
        ArgumentNullException.ThrowIfNull(calendar);

        TimeZoneInfo timeZone = GetTimeZone(calendar);
        DateTimeOffset utcInstant = instant.ToUniversalTime();
        DateOnly date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcInstant, timeZone).DateTime);

        for (int dayOffset = 0; dayOffset < MaxSearchDays; dayOffset++)
        {
            IReadOnlyList<WorkingInterval> intervals = GetIntervals(calendar, date);
            for (int index = intervals.Count - 1; index >= 0; index--)
            {
                WorkingInterval interval = intervals[index];

                if (utcInstant >= interval.End)
                {
                    return interval.End;
                }

                if (utcInstant >= interval.Start)
                {
                    return utcInstant;
                }
            }

            date = date.AddDays(-1);
            utcInstant = EndOfUtcDay(date, timeZone);
        }

        throw new InvalidOperationException(
            $"Calendar '{calendar.Name}' has no working time within the supported search horizon.");
    }

    public DateTimeOffset AddWorkingMinutes(
        ProjectCalendar calendar,
        DateTimeOffset start,
        decimal workingMinutes)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        if (workingMinutes < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(workingMinutes), "Working minutes cannot be negative.");
        }

        DateTimeOffset cursor = NormalizeToNextWorkingTime(calendar, start);
        long remainingTicks = ToTicks(workingMinutes);
        if (remainingTicks == 0)
        {
            return cursor;
        }

        TimeZoneInfo timeZone = GetTimeZone(calendar);
        DateOnly date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cursor, timeZone).DateTime);

        for (int dayOffset = 0; dayOffset < MaxSearchDays; dayOffset++)
        {
            foreach (WorkingInterval interval in GetIntervals(calendar, date))
            {
                if (interval.End <= cursor)
                {
                    continue;
                }

                DateTimeOffset segmentStart = cursor > interval.Start ? cursor : interval.Start;
                if (segmentStart >= interval.End)
                {
                    continue;
                }

                long availableTicks = (interval.End - segmentStart).Ticks;
                if (remainingTicks <= availableTicks)
                {
                    return segmentStart.AddTicks(remainingTicks);
                }

                remainingTicks -= availableTicks;
                cursor = interval.End;
            }

            date = date.AddDays(1);
            cursor = StartOfUtcDay(date, timeZone);
        }

        throw new InvalidOperationException(
            $"Calendar '{calendar.Name}' could not fit the requested working duration within the supported search horizon.");
    }

    public DateTimeOffset SubtractWorkingMinutes(
        ProjectCalendar calendar,
        DateTimeOffset finish,
        decimal workingMinutes)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        if (workingMinutes < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(workingMinutes), "Working minutes cannot be negative.");
        }

        DateTimeOffset cursor = NormalizeToPreviousWorkingTime(calendar, finish);
        long remainingTicks = ToTicks(workingMinutes);
        if (remainingTicks == 0)
        {
            return cursor;
        }

        TimeZoneInfo timeZone = GetTimeZone(calendar);
        DateOnly date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cursor, timeZone).DateTime);

        for (int dayOffset = 0; dayOffset < MaxSearchDays; dayOffset++)
        {
            IReadOnlyList<WorkingInterval> intervals = GetIntervals(calendar, date);
            for (int index = intervals.Count - 1; index >= 0; index--)
            {
                WorkingInterval interval = intervals[index];
                if (interval.Start >= cursor)
                {
                    continue;
                }

                DateTimeOffset segmentEnd = cursor < interval.End ? cursor : interval.End;
                if (segmentEnd <= interval.Start)
                {
                    continue;
                }

                long availableTicks = (segmentEnd - interval.Start).Ticks;
                if (remainingTicks <= availableTicks)
                {
                    return segmentEnd.AddTicks(-remainingTicks);
                }

                remainingTicks -= availableTicks;
                cursor = interval.Start;
            }

            date = date.AddDays(-1);
            cursor = EndOfUtcDay(date, timeZone);
        }

        throw new InvalidOperationException(
            $"Calendar '{calendar.Name}' could not fit the requested negative working duration within the supported search horizon.");
    }

    public DateTimeOffset AddWorkingDays(
        ProjectCalendar calendar,
        DateTimeOffset start,
        decimal workingDays)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        if (calendar.WorkingHoursPerDay <= 0m)
        {
            throw new InvalidOperationException(
                $"Calendar '{calendar.Name}' must define positive working hours per day.");
        }

        return AddWorkingMinutes(
            calendar,
            start,
            workingDays * calendar.WorkingHoursPerDay * 60m);
    }

    public DateTimeOffset SubtractWorkingDays(
        ProjectCalendar calendar,
        DateTimeOffset finish,
        decimal workingDays)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        if (calendar.WorkingHoursPerDay <= 0m)
        {
            throw new InvalidOperationException(
                $"Calendar '{calendar.Name}' must define positive working hours per day.");
        }

        return SubtractWorkingMinutes(
            calendar,
            finish,
            workingDays * calendar.WorkingHoursPerDay * 60m);
    }

    public decimal GetWorkingMinutesBetween(
        ProjectCalendar calendar,
        DateTimeOffset start,
        DateTimeOffset finish)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        DateTimeOffset utcStart = start.ToUniversalTime();
        DateTimeOffset utcFinish = finish.ToUniversalTime();

        if (utcFinish < utcStart)
        {
            throw new ArgumentException("Finish must not precede start.", nameof(finish));
        }

        if (utcFinish == utcStart)
        {
            return 0m;
        }

        TimeZoneInfo timeZone = GetTimeZone(calendar);
        DateOnly date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcStart, timeZone).DateTime);
        DateOnly lastDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcFinish, timeZone).DateTime);
        long totalTicks = 0;

        for (int dayOffset = 0; dayOffset < MaxSearchDays; dayOffset++)
        {
            foreach (WorkingInterval interval in GetIntervals(calendar, date))
            {
                DateTimeOffset overlapStart = utcStart > interval.Start ? utcStart : interval.Start;
                DateTimeOffset overlapEnd = utcFinish < interval.End ? utcFinish : interval.End;

                if (overlapEnd > overlapStart)
                {
                    totalTicks += (overlapEnd - overlapStart).Ticks;
                }
            }

            if (date >= lastDate)
            {
                return totalTicks / (decimal)TimeSpan.TicksPerMinute;
            }

            date = date.AddDays(1);
        }

        throw new InvalidOperationException(
            $"Calendar '{calendar.Name}' exceeded the supported search horizon while calculating working time.");
    }

    public IReadOnlyDictionary<DateTimeOffset, decimal> GetWorkingMinuteOffsets(
        ProjectCalendar calendar,
        DateTimeOffset anchor,
        IEnumerable<DateTimeOffset> instants)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(instants);

        DateTimeOffset anchorUtc = anchor.ToUniversalTime();
        List<DateTimeOffset> targets = instants
            .Select(instant => instant.ToUniversalTime())
            .Distinct()
            .OrderBy(instant => instant)
            .ToList();

        var result = new Dictionary<DateTimeOffset, decimal>(targets.Count);
        List<DateTimeOffset> forwardTargets = targets
            .Where(instant => instant >= anchorUtc)
            .ToList();

        foreach (DateTimeOffset target in targets.Where(instant => instant < anchorUtc))
        {
            result[target] = -GetWorkingMinutesBetween(calendar, target, anchorUtc);
        }

        if (forwardTargets.Count == 0)
        {
            return result;
        }

        TimeZoneInfo timeZone = GetTimeZone(calendar);
        DateOnly firstDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(anchorUtc, timeZone).DateTime);
        DateOnly lastDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(forwardTargets[^1], timeZone).DateTime);

        var intervals = new List<WorkingInterval>();
        DateOnly date = firstDate;
        for (int dayOffset = 0; dayOffset < MaxSearchDays; dayOffset++)
        {
            intervals.AddRange(GetIntervals(calendar, date));
            if (date >= lastDate)
            {
                break;
            }

            date = date.AddDays(1);
        }

        intervals.Sort((left, right) => left.Start.CompareTo(right.Start));

        long accumulatedTicks = 0;
        int intervalIndex = 0;

        foreach (DateTimeOffset target in forwardTargets)
        {
            while (intervalIndex < intervals.Count &&
                   intervals[intervalIndex].End <= target)
            {
                WorkingInterval completed = intervals[intervalIndex];
                DateTimeOffset segmentStart = completed.Start < anchorUtc
                    ? anchorUtc
                    : completed.Start;

                if (completed.End > segmentStart)
                {
                    accumulatedTicks += (completed.End - segmentStart).Ticks;
                }

                intervalIndex++;
            }

            long targetTicks = accumulatedTicks;
            if (intervalIndex < intervals.Count)
            {
                WorkingInterval current = intervals[intervalIndex];
                DateTimeOffset segmentStart = current.Start < anchorUtc
                    ? anchorUtc
                    : current.Start;
                DateTimeOffset segmentEnd = target < current.End
                    ? target
                    : current.End;

                if (segmentEnd > segmentStart)
                {
                    targetTicks += (segmentEnd - segmentStart).Ticks;
                }
            }

            result[target] = targetTicks / (decimal)TimeSpan.TicksPerMinute;
        }

        return result;
    }

    public decimal GetSignedWorkingMinutesBetween(
        ProjectCalendar calendar,
        DateTimeOffset start,
        DateTimeOffset finish)
    {
        return finish >= start
            ? GetWorkingMinutesBetween(calendar, start, finish)
            : -GetWorkingMinutesBetween(calendar, finish, start);
    }

    private IReadOnlyList<WorkingInterval> GetIntervals(
        ProjectCalendar calendar,
        DateOnly date)
    {
        var key = (calendar.Id, date);
        if (_intervalCache.TryGetValue(key, out IReadOnlyList<WorkingInterval>? cached))
        {
            return cached;
        }

        TimeZoneInfo timeZone = GetTimeZone(calendar);
        List<ProjectCalendarDay> activeDays = calendar.Days
            .Where(day => !day.IsDeleted)
            .ToList();

        ProjectCalendarDay? definition = activeDays
            .SingleOrDefault(day => day.ExceptionDate == date);

        definition ??= activeDays.SingleOrDefault(day =>
            day.DayOfWeek == (int)date.DayOfWeek);

        if (definition is null)
        {
            if (activeDays.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Calendar '{calendar.Name}' is missing the recurring definition for {date.DayOfWeek}.");
            }

            cached = BuildLegacyIntervals(calendar, date, timeZone);
        }
        else if (!definition.IsWorkingDay)
        {
            cached = [];
        }
        else
        {
            List<CalendarWorkingIntervalDto> intervals =
                JsonSerializer.Deserialize<List<CalendarWorkingIntervalDto>>(
                    definition.IntervalsJson,
                    JsonOptions) ?? [];

            cached = BuildIntervals(date, intervals, timeZone);
        }

        _intervalCache[key] = cached;
        return cached;
    }

    private static IReadOnlyList<WorkingInterval> BuildLegacyIntervals(
        ProjectCalendar calendar,
        DateOnly date,
        TimeZoneInfo timeZone)
    {
        bool isWorking = (int)date.DayOfWeek switch
        {
            0 => calendar.SundayWorking,
            1 => calendar.MondayWorking,
            2 => calendar.TuesdayWorking,
            3 => calendar.WednesdayWorking,
            4 => calendar.ThursdayWorking,
            5 => calendar.FridayWorking,
            6 => calendar.SaturdayWorking,
            _ => false
        };

        if (!isWorking)
        {
            return [];
        }

        if (!calendar.WorkStart.HasValue || !calendar.WorkFinish.HasValue)
        {
            throw new InvalidOperationException(
                $"Legacy calendar '{calendar.Name}' has working weekdays but no shift start/finish times.");
        }

        TimeOnly start = calendar.WorkStart.Value;
        TimeOnly finish = calendar.WorkFinish.Value;
        int endDayOffset = finish > start ? 0 : 1;

        return BuildIntervals(
            date,
            [
                new CalendarWorkingIntervalDto
                {
                    StartHour = start.Hour + (start.Minute / 60m),
                    EndHour = finish.Hour + (finish.Minute / 60m),
                    EndDayOffset = endDayOffset
                }
            ],
            timeZone);
    }

    private static IReadOnlyList<WorkingInterval> BuildIntervals(
        DateOnly date,
        IReadOnlyCollection<CalendarWorkingIntervalDto> intervals,
        TimeZoneInfo timeZone)
    {
        if (intervals.Count == 0)
        {
            return [];
        }

        var result = new List<WorkingInterval>(intervals.Count);
        foreach (CalendarWorkingIntervalDto interval in intervals.OrderBy(x => x.StartHour))
        {
            if (interval.StartHour < 0m ||
                interval.StartHour >= 24m ||
                interval.EndHour < 0m ||
                interval.EndHour >= 24m ||
                interval.EndDayOffset is < 0 or > 1)
            {
                throw new InvalidOperationException("The persisted calendar contains an invalid working interval.");
            }

            DateTime localStart = LocalDateTime(date, interval.StartHour);
            DateTime localEnd = LocalDateTime(date.AddDays(interval.EndDayOffset), interval.EndHour);

            DateTimeOffset utcStart = ToUtc(localStart, timeZone, isStart: true);
            DateTimeOffset utcEnd = ToUtc(localEnd, timeZone, isStart: false);

            if (utcEnd <= utcStart)
            {
                throw new InvalidOperationException("The persisted calendar contains a non-positive working interval.");
            }

            result.Add(new WorkingInterval(utcStart, utcEnd));
        }

        return result;
    }

    private TimeZoneInfo GetTimeZone(ProjectCalendar calendar)
    {
        if (_timeZones.TryGetValue(calendar.Id, out TimeZoneInfo? cached))
        {
            return cached;
        }

        try
        {
            TimeZoneInfo timeZone = TimeZoneInfo.FindSystemTimeZoneById(calendar.TimeZoneId);
            _timeZones[calendar.Id] = timeZone;
            return timeZone;
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new InvalidOperationException(
                $"Calendar '{calendar.Name}' uses unknown time zone '{calendar.TimeZoneId}'.",
                exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new InvalidOperationException(
                $"Calendar '{calendar.Name}' uses invalid time zone '{calendar.TimeZoneId}'.",
                exception);
        }
    }

    private static DateTime LocalDateTime(DateOnly date, decimal hour)
    {
        long ticks = (long)decimal.Round(
            hour * TimeSpan.TicksPerHour,
            0,
            MidpointRounding.AwayFromZero);

        return DateTime.SpecifyKind(
            date.ToDateTime(TimeOnly.MinValue).AddTicks(ticks),
            DateTimeKind.Unspecified);
    }

    private static DateTimeOffset ToUtc(
        DateTime local,
        TimeZoneInfo timeZone,
        bool isStart)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);

        // A shift crossing the spring-forward gap loses the non-existent local
        // time. Move invalid endpoints to the first valid local minute.
        for (int minute = 0; timeZone.IsInvalidTime(local); minute++)
        {
            if (minute >= 180)
            {
                throw new InvalidOperationException(
                    $"Calendar interval falls inside an invalid local-time range in '{timeZone.Id}'.");
            }

            local = local.AddMinutes(1);
        }

        if (timeZone.IsAmbiguousTime(local))
        {
            TimeSpan[] offsets = timeZone.GetAmbiguousTimeOffsets(local);
            // On a fall-back transition, include both repeated hours in a
            // working interval: earliest UTC instant for the start, latest for end.
            TimeSpan offset = isStart ? offsets.Max() : offsets.Min();
            return new DateTimeOffset(local, offset).ToUniversalTime();
        }

        DateTime utc = TimeZoneInfo.ConvertTimeToUtc(local, timeZone);
        return new DateTimeOffset(utc, TimeSpan.Zero);
    }

    private static DateTimeOffset StartOfUtcDay(DateOnly localDate, TimeZoneInfo timeZone)
    {
        DateTime localStart = DateTime.SpecifyKind(
            localDate.ToDateTime(TimeOnly.MinValue),
            DateTimeKind.Unspecified);
        return ToUtc(localStart, timeZone, isStart: true);
    }

    private static DateTimeOffset EndOfUtcDay(DateOnly localDate, TimeZoneInfo timeZone)
    {
        DateTime localEnd = DateTime.SpecifyKind(
            localDate.ToDateTime(TimeOnly.MaxValue),
            DateTimeKind.Unspecified);
        return ToUtc(localEnd, timeZone, isStart: false);
    }

    private static long ToTicks(decimal workingMinutes)
    {
        decimal ticks = workingMinutes * TimeSpan.TicksPerMinute;
        if (ticks > long.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(workingMinutes), "Working duration is too large.");
        }

        return (long)decimal.Round(ticks, 0, MidpointRounding.AwayFromZero);
    }

    private sealed record WorkingInterval(DateTimeOffset Start, DateTimeOffset End);
}
