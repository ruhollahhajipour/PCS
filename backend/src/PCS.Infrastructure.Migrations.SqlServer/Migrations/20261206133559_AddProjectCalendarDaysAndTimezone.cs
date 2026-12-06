using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PCS.Infrastructure.Migrations.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectCalendarDaysAndTimezone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Activities_ProjectCalendars_CalendarId",
                table: "Activities");

            migrationBuilder.AddColumn<string>(
                name: "TimeZoneId",
                table: "ProjectCalendars",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "UTC");

            migrationBuilder.CreateTable(
                name: "ProjectCalendarDays",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CalendarId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DayOfWeek = table.Column<int>(type: "int", nullable: true),
                    ExceptionDate = table.Column<DateOnly>(type: "date", nullable: true),
                    IsWorkingDay = table.Column<bool>(type: "bit", nullable: false),
                    IntervalsJson = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false, defaultValue: "[]"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectCalendarDays", x => x.Id);
                    table.CheckConstraint("CK_ProjectCalendarDays_DayOfWeek", "(DayOfWeek IS NULL OR (DayOfWeek >= 0 AND DayOfWeek <= 6))");
                    table.CheckConstraint("CK_ProjectCalendarDays_WeekdayOrDate", "((DayOfWeek IS NOT NULL AND ExceptionDate IS NULL) OR (DayOfWeek IS NULL AND ExceptionDate IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_ProjectCalendarDays_ProjectCalendars_CalendarId",
                        column: x => x.CalendarId,
                        principalTable: "ProjectCalendars",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectCalendarDays_CalendarId_DayOfWeek",
                table: "ProjectCalendarDays",
                columns: new[] { "CalendarId", "DayOfWeek" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [DayOfWeek] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectCalendarDays_CalendarId_ExceptionDate",
                table: "ProjectCalendarDays",
                columns: new[] { "CalendarId", "ExceptionDate" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [ExceptionDate] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Activities_ProjectCalendars_CalendarId",
                table: "Activities",
                column: "CalendarId",
                principalTable: "ProjectCalendars",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Activities_ProjectCalendars_CalendarId",
                table: "Activities");

            migrationBuilder.DropTable(
                name: "ProjectCalendarDays");

            migrationBuilder.DropColumn(
                name: "TimeZoneId",
                table: "ProjectCalendars");

            migrationBuilder.AddForeignKey(
                name: "FK_Activities_ProjectCalendars_CalendarId",
                table: "Activities",
                column: "CalendarId",
                principalTable: "ProjectCalendars",
                principalColumn: "Id");
        }
    }
}
