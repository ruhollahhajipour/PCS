# Calendar-Aware CPM Engine — Architecture and Acceptance Specification

## Status

Design baseline for the next backend planning increment. This document does not claim that calendar-aware CPM is implemented.

## Current verified baseline

- `CPMScheduler` currently calculates CPM using integer day offsets.
- `Activity.CalendarId` exists and the calendar persistence/API work is in PR #36.
- `ProjectCalendar` stores a time-zone identifier, recurring weekday definitions, date-specific exceptions, and JSON working intervals.
- An interval can cross midnight through `EndDayOffset`.
- Activity relationships support FS, SS, FF, and SF with integer day lag/lead.
- The frontend already contains a richer calendar and CPM regression implementation. It is a useful behavioral reference, but the backend must remain the authoritative scheduling engine.

## Design goals

1. Make backend CPM the single source of truth for schedule calculations.
2. Resolve each activity to its explicit calendar, otherwise the project's default calendar.
3. Calculate in absolute instants while interpreting work patterns in each calendar's local time zone.
4. Support split shifts, overnight shifts, weekends, date exceptions, milestones, multiple calendars, and all four relationship types.
5. Keep existing API and persisted integer offset fields backward compatible during rollout.
6. Make schedule recalculation atomic: validate the entire network and all calendars before persisting any result.
7. Fail closed for invalid calendars, invalid time-zone identifiers, invalid intervals, missing default calendars, and unresolved activity calendar references.

## Proposed architecture

### Application contracts

- Add a read-only project calendar repository contract that returns the project calendars and their active day definitions in one tenant-scoped query.
- Add a pure `WorkingTimeCalendar` calculation component in the Application planning layer. It must not depend on EF Core, HTTP, or infrastructure.
- Keep network validation and topological sorting separate from time arithmetic.
- Keep the existing `ICpmScheduler` contract stable until the calendar-aware implementation passes parity and performance tests. Introduce a versioned calendar-aware scheduling result/contract for explicit date/time outputs during rollout.

### Calendar resolution

For every activity:

1. Use `Activity.CalendarId` when assigned.
2. Otherwise use the unique active project default calendar.
3. Reject an explicit calendar that is not active or not owned by the same project.
4. Use the project default calendar as the relationship-lag calendar until an explicit project-level lag-calendar policy is introduced.

No implicit global or cross-project calendar lookup is permitted.

### Time model

- Store and exchange schedule instants as UTC `DateTimeOffset`.
- Interpret recurring weekday rules, exception dates, and interval wall-clock times in `ProjectCalendar.TimeZoneId`.
- Convert each local interval boundary to UTC only at the arithmetic boundary.
- A date exception overrides the recurring weekday definition for that local date.
- A working interval is half-open `[start, end)` for consuming work. A calculated finish may equal the interval end; a positive subsequent duration advances to the next working interval.
- Validate intervals as finite, positive, non-overlapping, and within the supported day-offset range. Overnight intervals must not create ambiguous overlap with the following day's definitions.
- Invalid local wall times during a daylight-saving transition are advanced to the first valid local instant. Ambiguous local times use a documented deterministic offset policy and receive dedicated tests.
- Bound all calendar scans and arithmetic operations; throw a domain validation exception rather than looping indefinitely when no working time can be found.

### Duration and lag units

- Existing `Activity.Duration` and `ActivityRelationship.Lag` remain in working days for compatibility.
- Convert a duration to working hours using the resolved activity calendar's `WorkingHoursPerDay`.
- Convert relationship lag/lead using the project default calendar's `WorkingHoursPerDay`.
- Fractional working-day support and explicit hour-based lag are a later schema/API increment; do not silently reinterpret current integer fields.

### Forward pass

- Normalize an unconstrained start to the next valid working instant in the activity calendar.
- FS: successor start is constrained by predecessor finish plus lag, then normalized to the successor calendar.
- SS: successor start is constrained by predecessor start plus lag, then normalized to the successor calendar.
- FF: successor finish is constrained by predecessor finish plus lag; derive successor start by subtracting its duration on its own calendar.
- SF: successor finish is constrained by predecessor start plus lag; derive successor start by subtracting its duration on its own calendar.
- Apply supported activity constraints only after their exact semantics are specified and tested. Until then, reject unsupported constraint types rather than silently ignoring them.

### Backward pass and float

- Backward pass must use inverse working-time arithmetic with the same calendar/lag policies as the forward pass.
- Project completion is the maximum early finish instant across all activities.
- Total float is measured as working hours between early and late start using the activity calendar.
- Free float is calculated from the tightest outgoing relationship constraint, in the documented lag-calendar unit.
- Criticality uses a configurable numeric tolerance in working hours, not integer-day truncation.
- Preserve all parallel critical branches; do not reduce the critical path to one arbitrary chain.

### Persistence and API rollout

- Add explicit early/late schedule instant fields and hour-based float fields before switching the existing scheduler's persistence semantics.
- Keep legacy integer CPM offsets populated deterministically for existing consumers during the compatibility period.
- Include calendar ID and computed schedule instants in the Gantt/CPM DTO contract.
- Persist a complete schedule in one transaction after successful validation and calculation.
- Add a schedule version/data date only when a clear concurrency and baseline policy is agreed.

## Acceptance matrix

| Area | Required cases |
|---|---|
| Weekly patterns | 5-day, 6-day, 7-day, 24x7, non-working weekdays |
| Exceptions | Holiday, exceptional working day, consecutive exceptions |
| Shifts | Single shift, split shift, overnight shift, boundary finish |
| Time zones | UTC, IANA identifier, Windows identifier, DST spring-forward, DST fall-back |
| Calendars | Project default, activity override, mixed calendars, invalid/cross-project calendar |
| Relationships | FS, SS, FF, SF; positive lag; negative lead; zero duration |
| Network | Parallel critical branches, disconnected paths, milestones, cycle rejection |
| Arithmetic | Add/subtract working time, exact interval boundaries, no-working-time calendar, bounded scan |
| Persistence | SQLite and SQL Server, atomic rollback, legacy offset compatibility |
| Scale | 10k activities and representative dense EPC networks |

## Rollout gates

1. Land and validate the calendar persistence/API increment in PR #36 without merging the stacked chain.
2. Implement and unit-test the pure working-time arithmetic independently.
3. Add repository loading and tenant-safe calendar resolution.
4. Implement forward/backward pass and float calculations behind a separate contract.
5. Add provider integration tests and API/Gantt contract tests.
6. Compare backend outputs against the frontend regression corpus for identical inputs.
7. Only then route production CPM endpoints to the calendar-aware engine.

## Explicit non-goals for the first increment

- Full Primavera P6 parity.
- Resource leveling or resource-driven calendars.
- Multiple calendars per activity segment.
- Time-phased resource/cost loading.
- Automatic timezone guessing.
- Silent fallback to a standard calendar when a configured calendar is invalid.
