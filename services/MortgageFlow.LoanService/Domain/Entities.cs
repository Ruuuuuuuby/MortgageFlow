namespace MortgageFlow.LoanService.Domain;

public sealed class Borrower
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public ICollection<Loan> Loans { get; set; } = new List<Loan>();
}

public sealed class LoanStatus
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public ICollection<Loan> Loans { get; set; } = new List<Loan>();
}

public sealed class Loan
{
    public int Id { get; set; }
    public string LoanNumber { get; set; } = string.Empty;
    public int BorrowerId { get; set; }
    public Borrower Borrower { get; set; } = null!;
    public int LoanStatusId { get; set; }
    public LoanStatus LoanStatus { get; set; } = null!;
    public decimal Principal { get; set; }
    public decimal InterestRate { get; set; }
    public int TermMonths { get; set; }
    public string PropertyAddress { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = [];
    public ICollection<LoanStatusHistory> StatusHistory { get; set; } = new List<LoanStatusHistory>();
    public ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();
}

public sealed class LoanStatusHistory
{
    public long Id { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    public int LoanStatusId { get; set; }
    public LoanStatus LoanStatus { get; set; } = null!;
    public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AuditLog
{
    public long Id { get; set; }
    public int? LoanId { get; set; }
    public Loan? Loan { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? Details { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}
