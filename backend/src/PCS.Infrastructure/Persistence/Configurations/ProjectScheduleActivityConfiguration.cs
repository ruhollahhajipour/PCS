using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PCS.Domain.Entities.Planning;

namespace PCS.Infrastructure.Persistence.Configurations;

public sealed class ProjectScheduleActivityConfiguration : IEntityTypeConfiguration<ProjectScheduleActivity>
{
    public void Configure(EntityTypeBuilder<ProjectScheduleActivity> builder)
    {
        builder.ToTable("ProjectScheduleActivities");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.ActivityCode)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(x => x.ActivityName)
            .HasMaxLength(250)
            .IsRequired();

        builder.Property(x => x.WbsCode)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(x => x.WbsName)
            .HasMaxLength(250)
            .IsRequired();

        builder.Property(x => x.DurationWorkingHours)
            .HasPrecision(18, 4);

        builder.Property(x => x.TotalFloatHours)
            .HasPrecision(18, 4);

        builder.Property(x => x.FreeFloatHours)
            .HasPrecision(18, 4);

        builder.Property(x => x.DrivingFloatHours)
            .HasPrecision(18, 4);

        builder.HasOne(x => x.ProjectScheduleRun)
            .WithMany(x => x.Activities)
            .HasForeignKey(x => x.ProjectScheduleRunId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.CalendarSnapshot)
            .WithMany(x => x.Activities)
            .HasForeignKey(x => x.ProjectScheduleRunCalendarId)
            .OnDelete(DeleteBehavior.Restrict);

        // ActivityId intentionally has no FK: immutable schedule history must
        // remain queryable after source activities are removed or restructured.
        builder.HasIndex(x => new { x.ProjectScheduleRunId, x.ActivityId })
            .IsUnique();

        builder.HasIndex(x => new { x.ProjectScheduleRunId, x.WbsCode });
    }
}
