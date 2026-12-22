namespace MortgageFlow.LoanService.Contracts;

/// <summary>Financial facts not stored in LoanDb must be supplied by the caller.</summary>
public sealed record ValidateLoanRequest(
    decimal? PropertyValue,
    decimal? GrossMonthlyIncome,
    decimal? MonthlyDebtPayments,
    decimal? MonthlyPropertyTaxes,
    decimal? MonthlyInsurance,
    decimal? MonthlyHoa,
    int? CreditScore);

public sealed record ValidationIssueDto(string RuleId, string Message, string Severity, string? Field);
public sealed record LoanValidationResultDto(bool CanCommit, string Status, IReadOnlyList<ValidationIssueDto> Issues, LoanValidationCalculationsDto Calculations);
public sealed record LoanValidationCalculationsDto(decimal? LoanToValuePercent, decimal? DebtToIncomePercent, decimal? MonthlyPrincipalAndInterest, decimal? TotalMonthlyHousingExpenses);
