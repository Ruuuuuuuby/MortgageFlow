using Microsoft.EntityFrameworkCore;
using MortgageFlow.IntegrationService.Domain;

namespace MortgageFlow.IntegrationService.Data;

public sealed class IntegrationDbContext(DbContextOptions<IntegrationDbContext> options) : DbContext(options)
{
    public DbSet<IntegrationJob> IntegrationJobs => Set<IntegrationJob>();
    public DbSet<IntegrationAttempt> IntegrationAttempts => Set<IntegrationAttempt>();
    public DbSet<ExternalLoanMapping> ExternalLoanMappings => Set<ExternalLoanMapping>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<IntegrationJob>(e =>
        {
            e.ToTable("IntegrationJobs"); e.HasKey(x => x.Id);
            e.Property(x => x.LoanNumber).HasMaxLength(30).IsRequired();
            e.Property(x => x.OperationType).HasMaxLength(40).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(24).IsRequired();
            e.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            e.Property(x => x.LastError).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.Property(x => x.CorrelationId).HasMaxLength(80).IsRequired();
            e.HasIndex(x => new { x.Status, x.LeaseExpiresAt });
            e.HasIndex(x => new { x.LoanId, x.AggregateVersion });
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasIndex(x => new { x.Status, x.NextRetryAt, x.CreatedAt });
            e.HasIndex(x => new { x.LoanId, x.CreatedAt });
            e.HasMany(x => x.Attempts).WithOne(x => x.IntegrationJob).HasForeignKey(x => x.IntegrationJobId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<IntegrationAttempt>(e =>
        {
            e.ToTable("IntegrationAttempts"); e.HasKey(x => x.Id);
            e.Property(x => x.Result).HasMaxLength(40);
            e.Property(x => x.SanitizedErrorMessage).HasMaxLength(500);
            e.HasIndex(x => new { x.IntegrationJobId, x.AttemptNumber }).IsUnique();
            e.HasIndex(x => x.StartedAt);
        });
        model.Entity<ExternalLoanMapping>(e =>
        {
            e.ToTable("ExternalLoanMappings"); e.HasKey(x => x.Id);
            e.Property(x => x.ExternalLoanId).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.InternalLoanId).IsUnique();
            e.HasIndex(x => x.ExternalLoanId).IsUnique();
        });
    }
}
