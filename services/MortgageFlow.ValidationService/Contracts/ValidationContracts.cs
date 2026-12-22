using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace MortgageFlow.ValidationService.Contracts;

/// <summary>All borrower, property and payment figures must come from supplied or persisted data.</summary>
public sealed record LoanValidationRequest
{
    [Required, MaxLength(30)] public string? LoanNumber { get; init; }
    [Required, MaxLength(201)] public string? BorrowerName { get; init; }
    public decimal? LoanAmount { get; init; }
    public decimal? PropertyValue { get; init; }
    public decimal? GrossMonthlyIncome { get; init; }
    public decimal? MonthlyDebtPayments { get; init; }
    public decimal? MonthlyPropertyTaxes { get; init; }
    public decimal? MonthlyInsurance { get; init; }
    public decimal? MonthlyHoa { get; init; }
    public decimal? AnnualInterestRate { get; init; }
    public int? LoanTermMonths { get; init; }
    public int? CreditScore { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ValidationSeverity { Error, Warning, Information }
public sealed record ValidationIssue(string RuleId, string Message, ValidationSeverity Severity, string? Field = null);
public sealed record MortgageCalculations(decimal? LoanToValuePercent, decimal? DebtToIncomePercent, decimal? MonthlyPrincipalAndInterest, decimal? TotalMonthlyHousingExpenses);
public sealed record ValidationResponse(bool CanCommit, string Status, IReadOnlyList<ValidationIssue> Issues, MortgageCalculations Calculations);
public sealed record ValidationRuleDescriptor(string Id, string Name, string Description, ValidationSeverity Severity);

public sealed record CalculationRequest
{
    public decimal? GrossMonthlyIncome { get; init; }
    public decimal? MonthlyDebtPayments { get; init; }
    public decimal? MonthlyPrincipalAndInterest { get; init; }
    public decimal? MonthlyPropertyTaxes { get; init; }
    public decimal? MonthlyInsurance { get; init; }
    public decimal? MonthlyHoa { get; init; }
    public decimal? LoanAmount { get; init; }
    public decimal? PropertyValue { get; init; }
    public decimal? AnnualInterestRate { get; init; }
    public int? LoanTermMonths { get; init; }
}

public sealed record CalculationResponse(bool Success, string Metric, decimal? Value, string? Error);
