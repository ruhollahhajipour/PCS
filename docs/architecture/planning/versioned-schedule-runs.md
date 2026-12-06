# Versioned Project Schedule Runs — Design Baseline

## Context

The calendar-aware CPM engine currently returns a date/time preview. It deliberately does not overwrite the legacy integer CPM fields on `Activity`. Persisting calculated dates directly on `Activity` would erase previous schedule calculations and make audit, comparison, and baseline traceability difficult.

The repository already has immutable approved baseline snapshots (`ProjectBaseline` / `ProjectBaselineActivity`). A calculated schedule run is a different lifecycle object and must remain distinct from an approved baseline.

## Goals

1. Preserve every calculated schedule as an immutable, versioned run.
2. Allow a run to be previewed, published as current, or superseded without deleting historical runs.
3. Reproduce the calculation later using the exact calendars and activity/network inputs used at run time.
4. Keep approved baselines immutable and allow them to reference a specific published schedule run in a later increment.
5. Keep SQLite and SQL Server schema behavior equivalent.
6. Make publishing atomic and enforce at most one current published run per project at the database level.

## Proposed model

### ProjectScheduleRun

- Identity and project ownership: `Id`, `ProjectId`, `RunNumber`.
- Calculation window: `ProjectStartUtc`, optional `DataDateUtc`, `ProjectFinishUtc`, `ProjectDurationWorkingHours`.
- Provenance: `EngineVersion`, `InputHash`, `CreatedAt/CreatedBy`.
- Lifecycle: `Status` (`Preview`, `Published`, `Superseded`), `IsCurrent`, `PublishedAtUtc`, `PublishedBy`.
- Unique indexes: `(ProjectId, RunNumber)`; filtered unique `ProjectId WHERE IsCurrent = 1`.

### ProjectScheduleRunCalendar

One immutable row per calendar resolved during the run:

- Original `CalendarId`, `Name`, `TimeZoneId`.
- `DefinitionJson` containing recurring weekdays, date exceptions, working intervals, and the calendar's working-hours-per-day setting.
- The snapshot is intentionally independent of the mutable `ProjectCalendar` row.

### ProjectScheduleActivity

One immutable row per activity in the run:

- Original `ActivityId` (no FK, so history survives activity deletion/restructuring).
- Activity code/name, WBS code/name, duration, milestone flag.
- `ProjectScheduleRunCalendarId` pointing to the immutable calendar snapshot.
- Early/late start and finish UTC instants.
- Duration, total float, free float, and driving float in working hours.
- Critical flag and relationship-independent source facts needed to explain the result.

## Lifecycle

1. Preview: calculate and return results without writing schedule state.
2. Create run: calculate from tenant-scoped reads, then persist the run, calendar snapshots, and activity snapshots in one transaction. New runs start as `Preview`.
3. Publish: in one serializable transaction, verify the run belongs to the project and is still a preview; mark the previous current run `Superseded`; mark the selected run `Published` and `IsCurrent = true`.
4. Re-run: always creates a new run; it never edits a prior run.
5. Baseline: a future increment may create an approved `ProjectBaseline` from a selected published run. It must not silently baseline the latest preview.

## Concurrency and tenant safety

- All project, activity, relationship, and calendar reads remain tenant-filtered.
- The run and all child snapshots are written in one database transaction.
- Publishing uses serializable isolation and a filtered unique index as the final invariant.
- Every run lookup is scoped by both `ProjectId` and current tenant context.
- Snapshot child rows have a cascading FK to the run, but no FK to mutable Activity or ProjectCalendar rows.
- Deletion of a project remains governed by the existing project lifecycle; schedule history is not independently exposed across tenants.

## Compatibility

- Existing `Activity.EarlyStart/EarlyFinish/LateStart/LateFinish/TotalFloat/FreeFloat` integer fields remain unchanged during rollout.
- The legacy CPM endpoint remains unchanged.
- Calendar-aware results are exposed from a run-specific DTO and Gantt query before any legacy consumer is migrated.
- No existing baseline data is rewritten.

## Acceptance gates

- Provider-specific SQLite and SQL Server migrations.
- Atomic run creation and rollback tests.
- Two concurrent publish attempts cannot produce two current runs.
- Historical run remains readable after activity or calendar rename/soft delete.
- Snapshot JSON round-trip and engine-version/input-hash checks.
- Tenant isolation for list/get/publish endpoints.
- Gantt can select current or explicit run without mixing snapshots from different runs.
- Baseline creation can pin an explicit published run.

## Non-goals

- Resource loading/leveling.
- Automatic baseline approval.
- Silent recalculation on every activity edit.
- Destructive replacement of the legacy CPM columns.
