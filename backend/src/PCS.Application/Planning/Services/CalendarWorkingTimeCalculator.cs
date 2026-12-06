using PCS.Domain.Entities.Planning;

namespace PCS.Application.Planning.Services;

/// <summary>
/// Performs deterministic working-time arithmetic for a single project calendar.
/// Calendar wall-clock rules are evaluated in the calendar time zone; all public
/// instants are UTC so callers can safely combine activities using different zones.
/// </summary>
public sealed class CalendarWorkingTimeCalculator
{
    private const int MaxCalendarScanDays = 36_600;
    private readonly ProjectCalendar _calendar;
    private readonly TimeZoneInfo _timeZone;

    public CalendarWorkingTimeCalculator(ProjectCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        _calendar = calendar;

        if (string.IsNullOrWhiteSpace(calendar.TimeZoneId))
        {
            throw new ArgumentException("Calendar time zone is required.", nameof(calendar));
        }

        try
        {
            _timeZone = TimeZoneInfo.FindSystemTimeZoneById(calendar.TimeZoneId);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new ArgumentException(
                $"Calendar time zone '{calendar.TimeZoneId}' is not available.",
                nameof(calendar),
                exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new ArgumentException(
                $"Calendar time zone '{calendar.TimeZoneId}' is invalid.",
                nameof(calendar),
                exception);
        }

        ValidateDefinitions(calendar);
    }

    public DateTimeOffset NormalizeForward(DateTimeOffset instant)
    {
        instant = instant.ToUniversalTime();
        DateOnly localDate = LocalDate(instant);

        for (int offset = -1; offset <= MaxCalendarScanDays; offset++)
        {
            DateOnly date = localDate.AddDays(offset);
            foreach (var interval in GetIntervals(date))
            {
                if (instant < interval.StartUtc)
                {
                    return interval.StartUtc;
                }

                if (instant >= interval.StartUtc && instant < interval.EndUtc)
                {
                    return instant;
                }
            }
        }

        throw new InvalidOperationException(
            $"Calendar '{_calendar.Name}' has no reachable working interval after {instant:O}.");
    }

    public DateTimeOffset NormalizeBackward(DateTimeOffset instant)
    {
        instant = instant.ToUniversalTime();
        DateOnly localDate = LocalDate(instant);

        for (int offset = 1; offset >= -MaxCalendarScanDays; offset--)
        {
            DateOnly date = localDate.AddDays(offset);
            foreach (var interval in GetIntervals(date).OrderByDescending(x => x.EndUtc))
            {
                if (instant > interval.EndUtc)
                {
                    return interval.EndUtc;
                }

                if (instant >= interval.StartUtc && instant <= interval.EndUtc)
                {
                    return instant;
                }
            }
        }

        throw new InvalidOperationException(
            $"Calendar '{_calendar.Name}' has no reachable working interval before {instant:O}.");
    }

    public DateTimeOffset AddWorkingHours(DateTimeOffset start, decimal hours)
    {
        if (hours < 0m)
        {
            return SubtractWorkingHours(start, -hours);
        }

        if (hours == 0m)
        {
            return start.ToUniversalTime();
        }

        DateTimeOffset cursor = NormalizeForward(start);
        decimal remainingTicks = ToTicks(hours);

        for (int iteration = 0; iteration < MaxCalendarScanDays; iteration++)
        {
            var interval = FindForwardInterval(cursor);
            decimal availableTicks = interval.EndUtc.UtcTicks - cursor.UtcTicks;

            if (remainingTicks <= availableTicks)
            {
                return new DateTimeOffset(
                    checked(cursor.UtcTicks + (long)remainingTicks),
                    TimeSpan.Zero);
            }

            remainingTicks -= availableTicks;
            cursor = NormalizeForward(interval.EndUtc);
        }

        throw new InvalidOperationException(
            $"Working-time addition exceeded the scan limit for calendar '{_calendar.Name}'.");
    }

    public DateTimeOffset SubtractWorkingHours(DateTimeOffset finish, decimal hours)
    {
        if (hours < 0m)
        {
            return AddWorkingHours(finish, -hours);
        }

        if (hours == 0m)
        {
            return finish.ToUniversalTime();
        }

        DateTimeOffset cursor = NormalizeBackward(finish);
        decimal remainingTicks = ToTicks(hours);

        for (int iteration = 0; iteration < MaxCalendarScanDays; iteration++)
        {
            var interval = FindBackwardInterval(cursor);
            decimal availableTicks = cursor.UtcTicks - interval.StartUtc.UtcTicks;

            if (remainingTicks <= availableTicks)
            {
                return new DateTimeOffset(
                    checked(cursor.UtcTicks - (long)remainingTicks),
                    TimeSpan.Zero);
            }

            remainingTicks -= availableTicks;
            // Move strictly before the consumed interval. Normalizing the exact
            // start boundary is intentionally inclusive for zero-duration
            // milestones and would otherwise select the same interval again.
            cursor = NormalizeBackward(interval.StartUtc.AddTicks(-1));
        }

        throw new InvalidOperationException(
            $"Working-time subtraction exceeded the scan limit for calendar '{_calendar.Name}'.");
    }

    public decimal WorkingHoursBetween(DateTimeOffset start, DateTimeOffset finish)
    {
        start = start.ToUniversalTime();
        finish = finish.ToUniversalTime();

        if (finish < start)
        {
            return -WorkingHoursBetween(finish, start);
        }

        if (finish == start)
        {
            return 0m;
        }

        DateOnly firstDate = LocalDate(start).AddDays(-1);
        DateOnly lastDate = LocalDate(finish);
        decimal ticks = 0m;

        for (DateOnly date = firstDate; date <= lastDate; date = date.AddDays(1))
        {
            foreach (var interval in GetIntervals(date))
            {
                DateTimeOffset overlapStart = interval.StartUtc > start ? interval.StartUtc : start;
                DateTimeOffset overlapEnd = interval.EndUtc < finish ? interval.EndUtc : finish;

                if (overlapEnd > overlapStart)
                {
                    ticks += overlapEnd.UtcTicks - overlapStart.UtcTicks;
                }
            }
        }

        return ticks / TimeSpan.TicksPerHour;
    }

    public DateTimeOffset AddWorkingDays(DateTimeOffset start, decimal days)
    {
        decimal hoursPerDay = _calendar.WorkingHoursPerDay;
        if (hoursPerDay <= 0m)
        {
            throw new InvalidOperationException(
                $"Calendar '{_calendar.Name}' must define positive WorkingHoursPerDay.");
        }

        return AddWorkingHours(start, days * hoursPerDay);
    }

    public DateTimeOffset SubtractWorkingDays(DateTimeOffset finish, decimal days)
    {
        decimal hoursPerDay = _calendar.WorkingHoursPerDay;
        if (hoursPerDay <= 0m)
        {
            throw new InvalidOperationException(
                $"Calendar '{_calendar.Name}' must define positive WorkingHoursPerDay.");
        }

        return SubtractWorkingHours(finish, days * hoursPerDay);
    }

    private WorkingInterval FindForwardInterval(DateTimeOffset instant)
    {
        DateOnly localDate = LocalDate(instant);
        for (int offset = -1; offset <= MaxCalendarScanDays; offset++)
        {
            foreach (var interval in GetIntervals(localDate.AddDays(offset)))
            {
                if (instant >= interval.StartUtc && instant < interval.EndUtc)
                {
                    return interval;
                }

                if (instant < interval.StartUtc)
                {
                    return interval;
                }
            }
        }

        throw new InvalidOperationException("No forward working interval was found.");
    }

    private WorkingInterval FindBackwardInterval(DateTimeOffset instant)
    {
        DateOnly localDate = LocalDate(instant);
        for (int offset = 1; offset >= -MaxCalendarScanDays; offset--)
        {
            foreach (var interval in GetIntervals(localDate.AddDays(offset)).OrderByDescending(x => x.EndUtc))
            {
                if (instant >= interval.StartUtc && instant <= interval.EndUtc)
                {
                    return interval;
                }

                if (instant > interval.EndUtc)
                {
                    return interval;
                }
            }
        }

        throw new InvalidOperationException("No backward working interval was found.");
    }

    private IReadOnlyList<WorkingInterval> GetIntervals(DateOnly date)
    {
        ProjectCalendarDay? definition = _calendar.Days
            .Where(x => !x.IsDeleted && x.ExceptionDate == date)
            .OrderBy(x => x.Id)
            .FirstOrDefault();

        definition ??= _calendar.Days
            .Where(x => !x.IsDeleted && x.DayOfWeek == (int)date.DayOfWeek)
            .OrderBy(x => x.Id)
            .FirstOrDefault();

        if (definition is null || !definition.IsWorkingDay)
        {
            return [];
        }

        var intervals = System.Text.Json.JsonSerializer.Deserialize<List<CalendarInterval>>(
            definition.IntervalsJson,
            new System.Text.Json.JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? [];

        ValidateIntervals(intervals, date);

        return intervals
            .Select(interval =>
            {
                DateTime localStart = LocalBoundary(date, interval.StartHour, 0);
                DateTime localEnd = LocalBoundary(date, interval.EndHour, interval.EndDayOffset);
                return new WorkingInterval(
                    ResolveLocal(localStart, isStart: true),
                    ResolveLocal(localEnd, isStart: false));
            })
            .Where(x => x.EndUtc > x.StartUtc)
            .OrderBy(x => x.StartUtc)
            .ToList();
    }

    private void ValidateIntervals(
        IReadOnlyList<CalendarInterval> intervals,
        DateOnly date)
    {
        if (intervals.Count == 0)
        {
            throw new InvalidOperationException(
                $"Working calendar date '{date:yyyy-MM-dd}' has no intervals.");
        }

        var ordered = intervals.OrderBy(x => x.StartHour).ToList();
        for (int index = 0; index < ordered.Count; index++)
        {
            var interval = ordered[index];
            decimal end = interval.EndHour + interval.EndDayOffset * 24m;
            decimal duration = end - interval.StartHour;

            if (interval.StartHour < 0m ||
                interval.StartHour >= 24m ||
                interval.EndHour < 0m ||
                interval.EndHour >= 24m ||
                interval.EndDayOffset is < 0 or > 1 ||
                duration <= 0m ||
                duration > 24m ||
                (interval.EndDayOffset == 0 && interval.EndHour <= interval.StartHour))
            {
                throw new InvalidOperationException(
                    $"Calendar '{_calendar.Name}' contains an invalid interval on '{date:yyyy-MM-dd}'.");
            }

            if (index > 0)
            {
                var previous = ordered[index - 1];
                if (previous.EndDayOffset == 1 ||
                    interval.StartHour < previous.EndHour)
                {
                    throw new InvalidOperationException(
                        $"Calendar '{_calendar.Name}' contains overlapping intervals on '{date:yyyy-MM-dd}'.");
                }
            }

            if (interval.EndDayOffset == 1 && ordered.Count != 1)
            {
                throw new InvalidOperationException(
                    $"An overnight interval must be the only interval on '{date:yyyy-MM-dd}'.");
            }
        }
    }

    private DateOnly LocalDate(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, _timeZone).DateTime);

    private static DateTime LocalBoundary(DateOnly date, decimal hour, int dayOffset)
    {
        long ticks = decimal.ToInt64(decimal.Round(
            hour * TimeSpan.TicksPerHour,
            0,
            MidpointRounding.AwayFromZero));

        return DateTime.SpecifyKind(
            date.ToDateTime(TimeOnly.MinValue).AddDays(dayOffset).AddTicks(ticks),
            DateTimeKind.Unspecified);
    }

    private DateTimeOffset ResolveLocal(DateTime local, bool isStart)
    {
        // A wall-clock time skipped by a DST transition is advanced to the first
        // valid local minute. The bounded loop prevents malformed zone rules
        // from producing an unbounded calculation.
        for (int minute = 0; _timeZone.IsInvalidTime(local) && minute < 180; minute++)
        {
            local = local.AddMinutes(1);
        }

        if (_timeZone.IsInvalidTime(local))
        {
            throw new InvalidOperationException(
                $"Calendar boundary '{local:O}' is invalid in time zone '{_timeZone.Id}'.");
        }

        TimeSpan offset;
        if (_timeZone.IsAmbiguousTime(local))
        {
            TimeSpan[] offsets = _timeZone.GetAmbiguousTimeOffsets(local);
            // Start chooses the earlier instant; finish chooses the later instant.
            offset = isStart ? offsets.Max() : offsets.Min();
        }
        else
        {
            offset = _timeZone.GetUtcOffset(local);
        }

        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    private static decimal ToTicks(decimal hours) =>
        decimal.Round(
            hours * TimeSpan.TicksPerHour,
            0,
            MidpointRounding.AwayFromZero);

    private static void ValidateDefinitions(ProjectCalendar calendar)
    {
        if (calendar.Days is null)
        {
            throw new ArgumentException("Calendar day definitions are required.", nameof(calendar));
        }

        var weekdays = calendar.Days
            .Where(x => !x.IsDeleted && x.DayOfWeek.HasValue)
            .ToList();

        if (weekdays.Count != 7 ||
            weekdays.Select(x => x.DayOfWeek).Distinct().Count() != 7 ||
            weekdays.Any(x => x.DayOfWeek is < 0 or > 6))
        {
            throw new ArgumentException(
                "Calendar must define each recurring weekday exactly once.",
                nameof(calendar));
        }

        if (!weekdays.Any(x => x.IsWorkingDay) ||
            calendar.WorkingHoursPerDay <= 0m)
        {
            throw new ArgumentException(
                "Calendar must define working weekdays and positive working hours per day.",
                nameof(calendar));
        }

        var exceptions = calendar.Days
            .Where(x => !x.IsDeleted && x.ExceptionDate.HasValue)
            .ToList();

        if (exceptions.Select(x => x.ExceptionDate).Distinct().Count() != exceptions.Count)
        {
            throw new ArgumentException("Calendar exception dates must be unique.", nameof(calendar));
        }
    }

    private sealed record CalendarInterval(
        decimal StartHour,
        decimal EndHour,
        int EndDayOffset);

    private sealed record WorkingInterval(
        DateTimeOffset StartUtc,
        DateTimeOffset EndUtc);
}
