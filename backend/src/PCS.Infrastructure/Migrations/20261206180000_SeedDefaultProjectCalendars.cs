using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PCS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SeedDefaultProjectCalendars : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO "ProjectCalendars"
                (
                    "Id", "ProjectId", "Name", "Description", "TimeZoneId",
                    "WorkingDaysPerWeek", "WorkingHoursPerDay",
                    "SaturdayWorking", "SundayWorking", "MondayWorking",
                    "TuesdayWorking", "WednesdayWorking", "ThursdayWorking",
                    "FridayWorking", "WorkStart", "WorkFinish", "IsDefault",
                    "IsActive", "CreatedAt", "CreatedBy", "UpdatedAt",
                    "UpdatedBy", "IsDeleted", "DeletedAt", "DeletedBy"
                )
                SELECT
                    lower(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(6))),
                    p."Id",
                    CASE
                        WHEN EXISTS
                        (
                            SELECT 1
                            FROM "ProjectCalendars" existing
                            WHERE existing."ProjectId" = p."Id"
                              AND existing."Name" = 'Standard Project Calendar'
                        )
                        THEN 'PCS Default Calendar ' || substr(CAST(p."Id" AS TEXT), 1, 8)
                        ELSE 'Standard Project Calendar'
                    END,
                    NULL,
                    'UTC',
                    5,
                    8.0,
                    0, 0, 1, 1, 1, 1, 1,
                    '08:00:00',
                    '17:00:00',
                    1,
                    1,
                    strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                    NULL,
                    NULL,
                    NULL,
                    0,
                    NULL,
                    NULL
                FROM "Projects" p
                WHERE p."IsDeleted" = 0
                  AND NOT EXISTS
                  (
                      SELECT 1
                      FROM "ProjectCalendars" currentDefault
                      WHERE currentDefault."ProjectId" = p."Id"
                        AND currentDefault."IsDefault" = 1
                        AND currentDefault."IsActive" = 1
                        AND currentDefault."IsDeleted" = 0
                  );
                """);

            migrationBuilder.Sql("""
                WITH weekdays(dayOfWeek) AS
                (
                    VALUES (0), (1), (2), (3), (4), (5), (6)
                )
                INSERT INTO "ProjectCalendarDays"
                (
                    "Id", "CalendarId", "DayOfWeek", "ExceptionDate",
                    "IsWorkingDay", "IntervalsJson", "Name",
                    "CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy",
                    "IsDeleted", "DeletedAt", "DeletedBy"
                )
                SELECT
                    lower(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(6))),
                    calendar."Id",
                    weekdays.dayOfWeek,
                    NULL,
                    CASE WHEN weekdays.dayOfWeek BETWEEN 1 AND 5 THEN 1 ELSE 0 END,
                    CASE
                        WHEN weekdays.dayOfWeek BETWEEN 1 AND 5
                        THEN '[{"startHour":8,"endHour":12,"endDayOffset":0},{"startHour":13,"endHour":17,"endDayOffset":0}]'
                        ELSE '[]'
                    END,
                    NULL,
                    strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                    NULL,
                    NULL,
                    NULL,
                    0,
                    NULL,
                    NULL
                FROM "ProjectCalendars" calendar
                CROSS JOIN weekdays
                WHERE calendar."IsDefault" = 1
                  AND calendar."IsActive" = 1
                  AND calendar."IsDeleted" = 0
                  AND NOT EXISTS
                  (
                      SELECT 1
                      FROM "ProjectCalendarDays" existingDay
                      WHERE existingDay."CalendarId" = calendar."Id"
                        AND existingDay."DayOfWeek" = weekdays.dayOfWeek
                        AND existingDay."IsDeleted" = 0
                  );
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Calendar rows are user-editable project data. Keep them on rollback
            // rather than deleting calendars that may already have been customized.
        }
    }
}
