using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PCS.Domain.Entities.Planning;

namespace PCS.Infrastructure.Persistence.Configurations;

public sealed class ProjectScheduleRunCalendarConfiguration : IEntityTypeConfiguration<ProjectScheduleRunCalendar>
{
    public void Configure(EntityTypeBuilder<ProjectScheduleRunCalendar> builder)
    {
        builder.ToTable("ProjectScheduleRunCalendars");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Name)
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(x => x.TimeZoneId)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(x => x.WorkingHoursPerDay)
            .HasPrecision(5, 2);

        builder.Property(x => x.DefinitionJson)
            .IsRequired();

        builder.HasOne(x => x.ProjectScheduleRun)
            .WithMany(x => x.Calendars)
            .HasForeignKey(x => x.ProjectScheduleRunId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.ProjectScheduleRunId, x.CalendarId })
            .IsUnique();
    }
}
