using Microsoft.Extensions.Options;
using MortgageFlow.ValidationService.Calculations;
using MortgageFlow.ValidationService.Contracts;

namespace MortgageFlow.ValidationService.Validation;

public sealed class ValidationThresholds
{
    public decimal DtiWarningPercent { get; set; } = 43m;
    public decimal LtvWarningPercent { get; set; } = 80m;
    public int CreditScoreReviewBelow { get; set; } = 620;
}

public sealed record ValidationRuleResult(string RuleId, string Message, ValidationSeverity Severity, string? Field = null);

public interface ILoanValidationRule
{
    string Id { get; }
    string Name { get; }
    string Description { get; }
    ValidationSeverity DefaultSeverity { get; }
    IEnumerable<ValidationRuleResult> Evaluate(LoanValidationRequest request);
}

public sealed class RequiredFieldsRule : ILoanValidationRule
{
    public string Id => "required-fields";
    public string Name => "Required fields";
    public string Description => "Requires loan and borrower identity plus every input needed to calculate affordability.";
    public ValidationSeverity DefaultSeverity => ValidationSeverity.Error;
    public IEnumerable<ValidationRuleResult> Evaluate(LoanValidationRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.LoanNumber)) yield return new(Id, "Loan number is required.", ValidationSeverity.Error, "loanNumber");
        if (string.IsNullOrWhiteSpace(r.BorrowerName)) yield return new(Id, "Borrower name is required.", ValidationSeverity.Error, "borrowerName");
        foreach (var field in new (string Name, object? Value)[] { ("loanAmount", r.LoanAmount), ("propertyValue", r.PropertyValue), ("grossMonthlyIncome", r.GrossMonthlyIncome), ("monthlyDebtPayments", r.MonthlyDebtPayments), ("monthlyPropertyTaxes", r.MonthlyPropertyTaxes), ("monthlyInsurance", r.MonthlyInsurance), ("monthlyHoa", r.MonthlyHoa), ("annualInterestRate", r.AnnualInterestRate), ("loanTermMonths", r.LoanTermMonths), ("creditScore", r.CreditScore) })
            if (field.Value is null) yield return new(Id, $"{field.Name} is required. Missing financial inputs are not estimated.", ValidationSeverity.Error, field.Name);
    }
}

public sealed class LoanAmountRule : ILoanValidationRule
{
    public string Id => "loan-amount";
    public string Name => "Loan amount";
    public string Description => "Loan amount must be greater than zero.";
    public ValidationSeverity DefaultSeverity => ValidationSeverity.Error;
    public IEnumerable<ValidationRuleResult> Evaluate(LoanValidationRequest r)
    {
        if (r.LoanAmount is <= 0) yield return new(Id, "Loan amount must be greater than zero.", ValidationSeverity.Error, "loanAmount");
        else if (r.LoanAmount > MortgageCalculator.MaximumFinancialAmount) yield return new(Id, "Loan amount must not exceed 1,000,000,000.", ValidationSeverity.Error, "loanAmount");
    }
}

public sealed class IncomeRule : ILoanValidationRule
{
    public string Id => "income";
    public string Name => "Income";
    public string Description => "Gross monthly income must be greater than zero.";
    public ValidationSeverity DefaultSeverity => ValidationSeverity.Error;
    public IEnumerable<ValidationRuleResult> Evaluate(LoanValidationRequest r) { if (r.GrossMonthlyIncome is <= 0) yield return new(Id, "Gross monthly income must be greater than zero.", ValidationSeverity.Error, "grossMonthlyIncome"); }
}

public sealed class FinancialInputsRule : ILoanValidationRule
{
    public string Id => "financial-inputs";
    public string Name => "Financial inputs";
    public string Description => "Rates, terms, property values and monthly expenses must be within calculable ranges.";
    public ValidationSeverity DefaultSeverity => ValidationSeverity.Error;
    public IEnumerable<ValidationRuleResult> Evaluate(LoanValidationRequest r)
    {
        if (r.PropertyValue is <= 0 or > MortgageCalculator.MaximumFinancialAmount) yield return new(Id, "Property value must be greater than zero and no more than 1,000,000,000.", ValidationSeverity.Error, "propertyValue");
        if (r.MonthlyDebtPayments is < 0 or > MortgageCalculator.MaximumFinancialAmount) yield return new(Id, "Monthly debt payments must be between zero and 1,000,000,000.", ValidationSeverity.Error, "monthlyDebtPayments");
        if (r.GrossMonthlyIncome is > MortgageCalculator.MaximumFinancialAmount) yield return new(Id, "Gross monthly income must not exceed 1,000,000,000.", ValidationSeverity.Error, "grossMonthlyIncome");
        if (r.MonthlyPropertyTaxes is < 0 or > MortgageCalculator.MaximumFinancialAmount) yield return new(Id, "Monthly property taxes must be between zero and 1,000,000,000.", ValidationSeverity.Error, "monthlyPropertyTaxes");
        if (r.MonthlyInsurance is < 0 or > MortgageCalculator.MaximumFinancialAmount) yield return new(Id, "Monthly insurance must be between zero and 1,000,000,000.", ValidationSeverity.Error, "monthlyInsurance");
        if (r.MonthlyHoa is < 0 or > MortgageCalculator.MaximumFinancialAmount) yield return new(Id, "Monthly HOA must be between zero and 1,000,000,000.", ValidationSeverity.Error, "monthlyHoa");
        if (r.AnnualInterestRate is < 0 or > 100) yield return new(Id, "Annual interest rate must be between 0 and 100 percent.", ValidationSeverity.Error, "annualInterestRate");
        if (r.LoanTermMonths is < 1 or > 480) yield return new(Id, "Loan term must be between 1 and 480 months.", ValidationSeverity.Error, "loanTermMonths");
    }
}

public sealed class DtiRule(MortgageCalculator calculator, IOptions<ValidationThresholds> thresholds) : ILoanValidationRule
{
    public string Id => "dti";
    public string Name => "Debt-to-income";
    public string Description => $"Warn when DTI exceeds {thresholds.Value.DtiWarningPercent}% (demonstration threshold).";
    public ValidationSeverity DefaultSeverity => ValidationSeverity.Warning;
    public IEnumerable<ValidationRuleResult> Evaluate(LoanValidationRequest r)
    {
        if (r.GrossMonthlyIncome is null or <= 0 || r.MonthlyDebtPayments is null || r.MonthlyPropertyTaxes is null || r.MonthlyInsurance is null || r.MonthlyHoa is null) yield break;
        var payment = calculator.CalculateMonthlyPrincipalAndInterest(r.LoanAmount, r.AnnualInterestRate, r.LoanTermMonths);
        if (!payment.Success) yield break;
        var housing = calculator.CalculateTotalMonthlyHousingExpenses(payment.Value, r.MonthlyPropertyTaxes, r.MonthlyInsurance, r.MonthlyHoa);
        var dti = calculator.CalculateDti(r.GrossMonthlyIncome, r.MonthlyDebtPayments, housing.Value);
        if (dti.Success && dti.Value > thresholds.Value.DtiWarningPercent) yield return new(Id, $"DTI is {dti.Value:0.##}%, above the {thresholds.Value.DtiWarningPercent}% demonstration warning threshold.", ValidationSeverity.Warning, "grossMonthlyIncome");
    }
}

public sealed class LtvRule(MortgageCalculator calculator, IOptions<ValidationThresholds> thresholds) : ILoanValidationRule
{
    public string Id => "ltv";
    public string Name => "Loan-to-value";
    public string Description => $"Warn when LTV exceeds {thresholds.Value.LtvWarningPercent}% (demonstration threshold).";
    public ValidationSeverity DefaultSeverity => ValidationSeverity.Warning;
    public IEnumerable<ValidationRuleResult> Evaluate(LoanValidationRequest r)
    {
        var ltv = calculator.CalculateLtv(r.LoanAmount, r.PropertyValue);
        if (ltv.Success && ltv.Value > thresholds.Value.LtvWarningPercent) yield return new(Id, $"LTV is {ltv.Value:0.##}%, above the {thresholds.Value.LtvWarningPercent}% demonstration warning threshold.", ValidationSeverity.Warning, "propertyValue");
    }
}

public sealed class CreditScoreRule(IOptions<ValidationThresholds> thresholds) : ILoanValidationRule
{
    public string Id => "credit-score";
    public string Name => "Credit score";
    public string Description => $"Warn for a credit score below {thresholds.Value.CreditScoreReviewBelow} (demonstration manual-review threshold).";
    public ValidationSeverity DefaultSeverity => ValidationSeverity.Warning;
    public IEnumerable<ValidationRuleResult> Evaluate(LoanValidationRequest r)
    {
        if (r.CreditScore is < 300 or > 850) yield return new(Id, "Credit score must be between 300 and 850.", ValidationSeverity.Error, "creditScore");
        else if (r.CreditScore is not null && r.CreditScore < thresholds.Value.CreditScoreReviewBelow) yield return new(Id, $"Credit score is below {thresholds.Value.CreditScoreReviewBelow}; manual review is recommended under this demonstration rule.", ValidationSeverity.Warning, "creditScore");
    }
}

public sealed class InformationRule : ILoanValidationRule
{
    public string Id => "demonstration-notice";
    public string Name => "Demonstration rules notice";
    public string Description => "Explains the educational nature of these rules.";
    public ValidationSeverity DefaultSeverity => ValidationSeverity.Information;
    public IEnumerable<ValidationRuleResult> Evaluate(LoanValidationRequest request) { yield return new(Id, "These demonstration thresholds are educational examples, not universal underwriting requirements or a credit decision.", ValidationSeverity.Information); }
}

public sealed class LoanValidationEngine(IEnumerable<ILoanValidationRule> rules, MortgageCalculator calculator)
{
    private readonly ILoanValidationRule[] _rules = rules.ToArray();
    public IReadOnlyList<ILoanValidationRule> Rules => _rules;

    public ValidationResponse Evaluate(LoanValidationRequest request)
    {
        var issues = _rules.SelectMany(rule => rule.Evaluate(request)).ToArray();
        var payment = calculator.CalculateMonthlyPrincipalAndInterest(request.LoanAmount, request.AnnualInterestRate, request.LoanTermMonths);
        var housing = calculator.CalculateTotalMonthlyHousingExpenses(payment.Value, request.MonthlyPropertyTaxes, request.MonthlyInsurance, request.MonthlyHoa);
        var ltv = calculator.CalculateLtv(request.LoanAmount, request.PropertyValue);
        var dti = calculator.CalculateDti(request.GrossMonthlyIncome, request.MonthlyDebtPayments, housing.Value);
        var calculations = new MortgageCalculations(ltv.Value, dti.Value, payment.Value, housing.Value);
        var blocked = issues.Any(x => x.Severity == ValidationSeverity.Error);
        var warning = issues.Any(x => x.Severity == ValidationSeverity.Warning);
        var responseIssues = issues.Select(x => new Contracts.ValidationIssue(x.RuleId, x.Message, x.Severity, x.Field)).ToArray();
        return new ValidationResponse(!blocked, blocked ? "Blocked" : warning ? "ReviewRecommended" : "Passed", responseIssues, calculations);
    }

    public IReadOnlyList<Contracts.ValidationRuleDescriptor> DescribeRules() => _rules.Select(x => new Contracts.ValidationRuleDescriptor(x.Id, x.Name, x.Description, x.DefaultSeverity)).ToArray();
}
