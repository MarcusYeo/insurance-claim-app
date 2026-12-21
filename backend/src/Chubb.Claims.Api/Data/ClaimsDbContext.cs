using Chubb.Claims.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Chubb.Claims.Api.Data;

public sealed class ClaimsDbContext(DbContextOptions<ClaimsDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<ClaimsOfficer> Officers => Set<ClaimsOfficer>();
    public DbSet<Policy> Policies => Set<Policy>();
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<ClaimDocument> ClaimDocuments => Set<ClaimDocument>();
    public DbSet<ClaimAssessment> ClaimAssessments => Set<ClaimAssessment>();
    public DbSet<ClaimPayment> ClaimPayments => Set<ClaimPayment>();
    public DbSet<ReserveHistory> ReserveHistory => Set<ReserveHistory>();
    public DbSet<ClaimActivity> ClaimActivities => Set<ClaimActivity>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Email).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PasswordHash).HasMaxLength(500).IsRequired();
            entity.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Role).HasConversion<string>().HasMaxLength(40).IsRequired();
            entity.HasIndex(x => x.Email).IsUnique();
        });

        modelBuilder.Entity<Customer>(entity =>
        {
            entity.ToTable("customers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Phone).HasMaxLength(40);
            entity.Property(x => x.Market).HasMaxLength(8).IsRequired();
            entity.HasOne(x => x.User).WithOne(x => x.Customer).HasForeignKey<Customer>(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => x.UserId).IsUnique();
            entity.HasIndex(x => x.Market);
        });

        modelBuilder.Entity<ClaimsOfficer>(entity =>
        {
            entity.ToTable("claims_officers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Market).HasMaxLength(16).IsRequired();
            entity.Property(x => x.ApprovalLimitMyr).HasPrecision(18, 2);
            entity.HasOne(x => x.User).WithOne(x => x.Officer).HasForeignKey<ClaimsOfficer>(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => x.UserId).IsUnique();
        });

        modelBuilder.Entity<Policy>(entity =>
        {
            entity.ToTable("policies");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.PolicyNumber).HasMaxLength(40).IsRequired();
            entity.Property(x => x.PolicyType).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(x => x.ProductName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Market).HasMaxLength(8).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            entity.Property(x => x.RiskDescription).HasMaxLength(500).IsRequired();
            entity.Property(x => x.CoverageLimit).HasPrecision(18, 2);
            entity.Property(x => x.Excess).HasPrecision(18, 2);
            entity.HasOne(x => x.Customer).WithMany(x => x.Policies).HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => x.PolicyNumber).IsUnique();
            entity.HasIndex(x => new { x.CustomerId, x.PolicyType });
            entity.HasIndex(x => x.Market);
        });

        modelBuilder.Entity<Claim>(entity =>
        {
            entity.ToTable("claims");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ClaimNumber).HasMaxLength(40).IsRequired();
            entity.Property(x => x.ClaimType).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(40).IsRequired();
            entity.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20).IsRequired();
            // PostgreSQL system column used as an optimistic concurrency token for every claim update.
            entity.Property<uint>("xmin").IsRowVersion();
            entity.Property(x => x.Market).HasMaxLength(8).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(4000).IsRequired();
            entity.Property(x => x.InfoRequestMessage).HasMaxLength(2000);
            entity.Property(x => x.CustomerResponseMessage).HasMaxLength(4000);
            entity.Property(x => x.RejectionReason).HasMaxLength(2000);
            foreach (var money in new[]
                     {
                         nameof(Claim.ClaimedAmount), nameof(Claim.EstimatedReserve),
                         nameof(Claim.ApprovedAmount), nameof(Claim.TotalPaid)
                     })
            {
                entity.Property(money).HasPrecision(18, 2);
            }

            entity.HasOne(x => x.Customer).WithMany(x => x.Claims).HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Policy).WithMany(x => x.Claims).HasForeignKey(x => x.PolicyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.AssignedOfficer).WithMany(x => x.AssignedClaims)
                .HasForeignKey(x => x.AssignedOfficerId).OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(x => x.ClaimNumber).IsUnique();
            entity.HasIndex(x => x.CustomerId);
            entity.HasIndex(x => x.PolicyId);
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.Market);
            entity.HasIndex(x => x.ClaimType);
            entity.HasIndex(x => x.Priority);
            entity.HasIndex(x => x.CreatedAt);
            entity.HasIndex(x => new { x.AssignedOfficerId, x.Status });
            entity.HasIndex(x => new { x.Status, x.AssignedOfficerId });
        });

        modelBuilder.Entity<ClaimDocument>(entity =>
        {
            entity.ToTable("claim_documents");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.StoredName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(120).IsRequired();
            entity.Property(x => x.DocumentType).HasMaxLength(80).IsRequired();
            entity.Property(x => x.UploadedByName).HasMaxLength(160).IsRequired();
            entity.HasOne(x => x.Claim).WithMany(x => x.Documents).HasForeignKey(x => x.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => x.ClaimId);
        });

        modelBuilder.Entity<ClaimAssessment>(entity =>
        {
            entity.ToTable("claim_assessments");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AssessorName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.AssessmentNotes).HasMaxLength(4000).IsRequired();
            entity.Property(x => x.Decision).HasMaxLength(40).IsRequired();
            entity.Property(x => x.RecommendedAmount).HasPrecision(18, 2);
            entity.HasOne(x => x.Claim).WithMany(x => x.Assessments).HasForeignKey(x => x.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => x.ClaimId);
        });

        modelBuilder.Entity<ClaimPayment>(entity =>
        {
            entity.ToTable("claim_payments");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            entity.Property(x => x.PaymentReference).HasMaxLength(80).IsRequired();
            entity.Property(x => x.PaymentMethod).HasMaxLength(60).IsRequired();
            entity.Property(x => x.Notes).HasMaxLength(1000);
            entity.Property(x => x.RecordedByName).HasMaxLength(160).IsRequired();
            entity.HasOne(x => x.Claim).WithMany(x => x.Payments).HasForeignKey(x => x.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => x.ClaimId);
            entity.HasIndex(x => x.PaymentReference).IsUnique();
        });

        modelBuilder.Entity<ReserveHistory>(entity =>
        {
            entity.ToTable("reserve_history");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.PreviousReserve).HasPrecision(18, 2);
            entity.Property(x => x.NewReserve).HasPrecision(18, 2);
            entity.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.ChangedByName).HasMaxLength(160).IsRequired();
            entity.HasOne(x => x.Claim).WithMany(x => x.ReserveHistory).HasForeignKey(x => x.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => x.ClaimId);
        });

        modelBuilder.Entity<ClaimActivity>(entity =>
        {
            entity.ToTable("claim_activities");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(40);
            entity.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(40);
            entity.Property(x => x.Action).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Notes).HasMaxLength(4000);
            entity.Property(x => x.PerformedByName).HasMaxLength(160).IsRequired();
            entity.HasOne(x => x.Claim).WithMany(x => x.Activities).HasForeignKey(x => x.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => x.ClaimId);
        });

        modelBuilder.Entity<OutboxEvent>(entity =>
        {
            entity.ToTable("outbox_events");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Sequence).UseIdentityByDefaultColumn();
            entity.Property(x => x.EventType).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
            entity.Property(x => x.LastError).HasMaxLength(2000);
            entity.HasIndex(x => x.Sequence).IsUnique();
            entity.HasIndex(x => new { x.PublishedAt, x.NextAttemptAt });
            entity.HasIndex(x => x.AggregateId);
        });
    }
}
