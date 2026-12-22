using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace MortgageFlow.MockEncompassService.Contracts;

public sealed record TokenRequest([FromForm(Name = "grant_type")] string GrantType, [FromForm(Name = "client_id")] string ClientId, [FromForm(Name = "client_secret")] string ClientSecret);
public sealed record TokenResponse(string AccessToken, string TokenType, int ExpiresIn);
public sealed record ExternalLoanRequest([Required] string InternalLoanId, [Required, MaxLength(30)] string LoanNumber, [Required, MaxLength(201)] string BorrowerName, [Required, EmailAddress] string BorrowerEmail, [Range(0.01, 1000000000)] decimal Principal, [Range(0, 100)] decimal InterestRate, [Range(1, 480)] int TermMonths, [Required, MaxLength(300)] string PropertyAddress, [Required] string Status, [Range(0, long.MaxValue)] long AggregateVersion = 0);
public sealed record ExternalLoanResponse(string ExternalLoanId, string LoanNumber, string Status, DateTime UpdatedAtUtc, long AggregateVersion);
public sealed record ExternalBorrowerResponse(string ExternalBorrowerId, string FirstName, string LastName, string Email);
public sealed record ExternalBorrowerUpdateRequest([Required, MaxLength(100)] string FirstName, [Required, MaxLength(100)] string LastName, [Required, EmailAddress] string Email);
public sealed record DocumentMetadataRequest([Required, MaxLength(255)] string FileName, [Required, MaxLength(80)] string DocumentType, [Range(0, 100000000)] long SizeBytes, [MaxLength(500)] string? Description);
public sealed record DocumentMetadataResponse(string DocumentId, string ExternalLoanId, string FileName, string DocumentType, long SizeBytes, string? Description, DateTime CreatedAtUtc);
public sealed record ConfigureFaultRequest([Required] string Mode, [Range(1, 1000)] int FailNextRequests, [Range(1, 120)] int? TimeoutSeconds = null);
public sealed record FaultPlanResponse(string? Mode, int RemainingRequests, int TimeoutSeconds);

public sealed record MockLoan(string ExternalLoanId, string InternalLoanId, string LoanNumber, string BorrowerName, string BorrowerEmail, decimal Principal, decimal InterestRate, int TermMonths, string PropertyAddress, string Status, DateTime UpdatedAtUtc, long AggregateVersion);
public sealed record MockBorrower(string ExternalBorrowerId, string LoanId, string FirstName, string LastName, string Email);
