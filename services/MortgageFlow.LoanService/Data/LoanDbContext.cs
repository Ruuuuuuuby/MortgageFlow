using Microsoft.EntityFrameworkCore;
using MortgageFlow.LoanService.Domain;

namespace MortgageFlow.LoanService.Data;

public sealed class LoanDbContext(DbContextOptions<LoanDbContext> options) : DbContext(options)
{
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<Borrower> Borrowers => Set<Borrower>();
    public DbSet<LoanStatus> LoanStatuses => Set<LoanStatus>();
    public DbSet<LoanStatusHistory> LoanStatusHistories => Set<LoanStatusHistory>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Borrower>(e =>
        {
            e.ToTable("Borrowers"); e.HasKey(x => x.Id);
            e.Property(x => x.FirstName).HasMaxLength(100).IsRequired();
            e.Property(x => x.LastName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Email).HasMaxLength(256).IsRequired();
            e.HasIndex(x => x.Email).IsUnique();
        });
        model.Entity<LoanStatus>(e =>
        {
            e.ToTable("LoanStatuses"); e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(40).IsRequired(); e.HasIndex(x => x.Name).IsUnique();
            e.HasData(new LoanStatus { Id = 1, Name = "Pending" }, new LoanStatus { Id = 2, Name = "Approved" }, new LoanStatus { Id = 3, Name = "Funded" }, new LoanStatus { Id = 4, Name = "Declined" });
        });
        model.Entity<Loan>(e =>
        {
            e.ToTable("Loans", t => { t.HasCheckConstraint("CK_Loans_Principal", "[Principal] > 0"); t.HasCheckConstraint("CK_Loans_InterestRate", "[InterestRate] >= 0 AND [InterestRate] <= 100"); t.HasCheckConstraint("CK_Loans_TermMonths", "[TermMonths] BETWEEN 1 AND 480"); });
            e.HasKey(x => x.Id); e.Property(x => x.LoanNumber).HasMaxLength(30).IsRequired(); e.HasIndex(x => x.LoanNumber).IsUnique();
            e.Property(x => x.Principal).HasPrecision(18, 2).IsRequired(); e.Property(x => x.InterestRate).HasPrecision(5, 3).IsRequired();
            e.Property(x => x.PropertyAddress).HasMaxLength(300).IsRequired(); e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.LoanStatusId, x.CreatedAtUtc }); e.HasIndex(x => x.BorrowerId);
            e.HasOne(x => x.Borrower).WithMany(x => x.Loans).HasForeignKey(x => x.BorrowerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.LoanStatus).WithMany(x => x.Loans).HasForeignKey(x => x.LoanStatusId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<LoanStatusHistory>(e =>
        {
            e.ToTable("LoanStatusHistory"); e.HasKey(x => x.Id); e.HasIndex(x => new { x.LoanId, x.ChangedAtUtc });
            e.HasOne(x => x.Loan).WithMany(x => x.StatusHistory).HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.LoanStatus).WithMany().HasForeignKey(x => x.LoanStatusId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AuditLog>(e =>
        {
            e.ToTable("AuditLogs"); e.HasKey(x => x.Id); e.Property(x => x.Action).HasMaxLength(80).IsRequired(); e.Property(x => x.Details).HasMaxLength(1000);
            e.HasIndex(x => new { x.LoanId, x.OccurredAtUtc });
            e.HasOne(x => x.Loan).WithMany(x => x.AuditLogs).HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.SetNull);
        });
    }
}
