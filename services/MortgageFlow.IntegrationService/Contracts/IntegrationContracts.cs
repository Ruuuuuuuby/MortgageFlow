using MortgageFlow.IntegrationService.Domain;

namespace MortgageFlow.IntegrationService.Contracts;

public sealed record IntegrationJobResponse(long Id, int LoanId, string LoanNumber, string OperationType, IntegrationJobStatus Status, int AttemptCount, int MaxAttempts, DateTime? NextRetryAt, string? LastError, DateTime CreatedAt, DateTime UpdatedAt, DateTime? CompletedAt, string CorrelationId, long? AggregateVersion);
public sealed record IntegrationAttemptResponse(long Id, long IntegrationJobId, int AttemptNumber, DateTime StartedAt, DateTime? CompletedAt, int? HttpStatusCode, string? Result, string? SanitizedErrorMessage);
public sealed record ExternalLoanMappingResponse(int InternalLoanId, string ExternalLoanId, long? LastSyncedVersion, DateTime CreatedAt, DateTime UpdatedAt);
public sealed record IntegrationJobListResponse(IReadOnlyList<IntegrationJobResponse> Items, int Page, int PageSize, int TotalCount);
public sealed record IntegrationStatisticsResponse(int Pending, int Processing, int RetryScheduled, int Succeeded, int DeadLettered, int Total);

public sealed record LoanServiceLoan(int Id, string LoanNumber, int BorrowerId, string BorrowerName, string BorrowerEmail, int LoanStatusId, string Status, decimal Principal, decimal InterestRate, int TermMonths, string PropertyAddress, DateTime CreatedAtUtc, DateTime UpdatedAtUtc, string RowVersion);
public sealed record ExternalLoanRequest(string InternalLoanId, string LoanNumber, string BorrowerName, string BorrowerEmail, decimal Principal, decimal InterestRate, int TermMonths, string PropertyAddress, string Status, long AggregateVersion);
public sealed record ExternalLoanResponse(string ExternalLoanId, string LoanNumber, string Status, DateTime UpdatedAtUtc, int? ResponseStatusCode = null, long AggregateVersion = 0);
public sealed record ExternalBorrowerResponse(string ExternalBorrowerId, string FirstName, string LastName, string Email);
public sealed record ExternalBorrowerUpdateRequest(string FirstName, string LastName, string Email);
public sealed record ExternalDocumentMetadataRequest(string FileName, string DocumentType, long SizeBytes, string? Description);
public sealed record ExternalDocumentMetadataResponse(string DocumentId, string ExternalLoanId, string FileName, string DocumentType, long SizeBytes, string? Description, DateTime CreatedAtUtc);
