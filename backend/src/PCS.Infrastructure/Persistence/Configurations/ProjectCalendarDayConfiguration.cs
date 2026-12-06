using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PCS.Domain.Entities.Planning;

namespace PCS.Infrastructure.Persistence.Configurations;

public sealed class ProjectCalendarDayConfiguration
    : IEntityTypeConfiguration<ProjectCalendarDay>
{
    public void Configure(EntityTypeBuilder<ProjectCalendarDay> builder)
    {
        builder.ToTable("ProjectCalendarDays", table =>
        {
            table.HasCheckConstraint(
                "CK_ProjectCalendarDays_WeekdayOrDate",
                "((DayOfWeek IS NOT NULL AND ExceptionDate IS NULL) OR (DayOfWeek IS NULL AND ExceptionDate IS NOT NULL))");

            table.HasCheckConstraint(
                "CK_ProjectCalendarDays_DayOfWeek",
                "(DayOfWeek IS NULL OR (DayOfWeek >= 0 AND DayOfWeek <= 6))");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.IntervalsJson)
            .HasMaxLength(4000)
            .IsRequired()
            .HasDefaultValue("[]");

        builder.Property(x => x.Name)
            .HasMaxLength(200);

        builder.HasOne(x => x.Calendar)
            .WithMany(x => x.Days)
            .HasForeignKey(x => x.CalendarId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new
        {
            x.CalendarId,
            x.DayOfWeek
        })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [DayOfWeek] IS NOT NULL");

        builder.HasIndex(x => new
        {
            x.CalendarId,
            x.ExceptionDate
        })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [ExceptionDate] IS NOT NULL");
    }
}
