using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PCS.Domain.Entities.Planning;

namespace PCS.Infrastructure.Persistence.Configurations;

public sealed class ProjectScheduleRunConfiguration : IEntityTypeConfiguration<ProjectScheduleRun>
{
    public void Configure(EntityTypeBuilder<ProjectScheduleRun> builder)
    {
        builder.ToTable("ProjectScheduleRuns");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.ProjectDurationWorkingHours)
            .HasPrecision(18, 4);

        builder.Property(x => x.EngineVersion)
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.InputHash)
            .HasMaxLength(128)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(x => x.PublishedBy)
            .HasMaxLength(200);

        builder.HasOne(x => x.Project)
            .WithMany()
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.ProjectId, x.RunNumber })
            .IsUnique();

        builder.HasIndex(x => x.ProjectId)
            .IsUnique()
            .HasFilter("[IsCurrent] = 1");
    }
}
