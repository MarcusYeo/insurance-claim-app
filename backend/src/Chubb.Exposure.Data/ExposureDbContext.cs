using Microsoft.EntityFrameworkCore;

namespace Chubb.Exposure.Data;

public sealed class ExposureDbContext(DbContextOptions<ExposureDbContext> options) : DbContext(options)
{
    public DbSet<ExposureRecord> Exposures => Set<ExposureRecord>();
    public DbSet<ExposureHistoryRecord> ExposureHistory => Set<ExposureHistoryRecord>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ExposureRecord>(entity =>
        {
            entity.ToTable("exposures");
            entity.HasKey(x => x.ClaimId);
            entity.Property(x => x.ClaimNumber).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Market).HasMaxLength(8).IsRequired();
            entity.Property(x => x.ClaimType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            foreach (var money in new[]
                     {
                         nameof(ExposureRecord.ClaimedAmount), nameof(ExposureRecord.EstimatedReserve),
                         nameof(ExposureRecord.ApprovedAmount), nameof(ExposureRecord.TotalPaid),
                         nameof(ExposureRecord.OutstandingExposure), nameof(ExposureRecord.ClaimedAmountMyr),
                         nameof(ExposureRecord.EstimatedReserveMyr), nameof(ExposureRecord.ApprovedAmountMyr),
                         nameof(ExposureRecord.TotalPaidMyr), nameof(ExposureRecord.OutstandingExposureMyr)
                     })
            {
                entity.Property(money).HasPrecision(18, 2);
            }

            entity.HasIndex(x => x.Market);
            entity.HasIndex(x => x.ClaimType);
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.OutstandingExposureMyr);
            entity.HasIndex(x => x.LastProcessedAt);
        });

        modelBuilder.Entity<ExposureHistoryRecord>(entity =>
        {
            entity.ToTable("exposure_history");
            entity.HasKey(x => x.EventId);
            entity.Property(x => x.ClaimNumber).HasMaxLength(40).IsRequired();
            entity.Property(x => x.EventType).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Market).HasMaxLength(8).IsRequired();
            entity.Property(x => x.ClaimType).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            foreach (var money in new[]
                     {
                         nameof(ExposureHistoryRecord.ClaimedAmount), nameof(ExposureHistoryRecord.EstimatedReserve),
                         nameof(ExposureHistoryRecord.ApprovedAmount), nameof(ExposureHistoryRecord.TotalPaid),
                         nameof(ExposureHistoryRecord.OutstandingExposure), nameof(ExposureHistoryRecord.ClaimedAmountMyr),
                         nameof(ExposureHistoryRecord.EstimatedReserveMyr), nameof(ExposureHistoryRecord.ApprovedAmountMyr),
                         nameof(ExposureHistoryRecord.TotalPaidMyr), nameof(ExposureHistoryRecord.OutstandingExposureMyr)
                     })
            {
                entity.Property(money).HasPrecision(18, 2);
            }

            entity.HasIndex(x => x.ClaimId);
            entity.HasIndex(x => x.OccurredAt);
            entity.HasIndex(x => x.ProcessedAt);
            entity.HasIndex(x => x.Market);
            entity.HasIndex(x => x.EventType);
        });

        modelBuilder.Entity<ProcessedEvent>(entity =>
        {
            entity.ToTable("processed_events");
            entity.HasKey(x => x.EventId);
            entity.Property(x => x.EventType).HasMaxLength(40).IsRequired();
            entity.HasIndex(x => x.ClaimId);
            entity.HasIndex(x => x.ProcessedAt);
        });
    }
}
