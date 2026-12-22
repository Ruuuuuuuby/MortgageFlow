using System.ComponentModel.DataAnnotations;

namespace MortgageFlow.LoanService.Contracts;

public sealed record CreateLoanRequest(
    [Required, MaxLength(30)] string LoanNumber,
    [Required, MaxLength(100)] string BorrowerFirstName,
    [Required, MaxLength(100)] string BorrowerLastName,
    [Required, EmailAddress, MaxLength(256)] string BorrowerEmail,
    [Range(typeof(decimal), "0.01", "1000000000")] decimal Principal,
    [Range(typeof(decimal), "0", "100")] decimal InterestRate,
    [Range(1, 480)] int TermMonths,
    [Required, MaxLength(300)] string PropertyAddress);

public sealed record UpdateLoanRequest(
    [Range(typeof(decimal), "0.01", "1000000000")] decimal Principal,
    [Range(typeof(decimal), "0", "100")] decimal InterestRate,
    [Range(1, 480)] int TermMonths,
    [Required, MaxLength(300)] string PropertyAddress,
    [Range(1, 4)] int LoanStatusId,
    [Required] string RowVersion);

public sealed record LoanResponse(int Id, string LoanNumber, int BorrowerId, string BorrowerName, string BorrowerEmail, int LoanStatusId, string Status, decimal Principal, decimal InterestRate, int TermMonths, string PropertyAddress, DateTime CreatedAtUtc, DateTime UpdatedAtUtc, string RowVersion);
public sealed record LoanListResponse(IReadOnlyList<LoanResponse> Items, int Page, int PageSize, int TotalCount);
public sealed record AuditLogResponse(long Id, string Action, string? Details, DateTime OccurredAtUtc);
public sealed record LoanStatisticsResponse(int TotalLoans, decimal TotalPrincipal, int Pending, int Approved, int Funded, int Declined);
