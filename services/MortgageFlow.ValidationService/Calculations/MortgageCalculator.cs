namespace MortgageFlow.ValidationService.Calculations;

public sealed record CalculationOutcome(bool Success, decimal? Value, string? Error)
{
    public static CalculationOutcome Ok(decimal value) => new(true, value, null);
    public static CalculationOutcome Invalid(string error) => new(false, null, error);
}

public sealed class MortgageCalculator
{
    public const decimal MaximumFinancialAmount = 1_000_000_000m;

    public CalculationOutcome CalculateLtv(decimal? loanAmount, decimal? propertyValue)
    {
        if (loanAmount is null || propertyValue is null) return CalculationOutcome.Invalid("Loan amount and property value are required.");
        if (loanAmount <= 0) return CalculationOutcome.Invalid("Loan amount must be greater than zero.");
        if (propertyValue <= 0) return CalculationOutcome.Invalid("Property value must be greater than zero.");
        if (loanAmount > MaximumFinancialAmount || propertyValue > MaximumFinancialAmount) return CalculationOutcome.Invalid("Loan amount and property value must not exceed 1,000,000,000.");
        return CalculationOutcome.Ok(decimal.Round(loanAmount.Value / propertyValue.Value * 100m, 2, MidpointRounding.AwayFromZero));
    }

    public CalculationOutcome CalculateDti(decimal? grossMonthlyIncome, decimal? monthlyDebtPayments, decimal? totalMonthlyHousingExpenses)
    {
        if (grossMonthlyIncome is null || monthlyDebtPayments is null || totalMonthlyHousingExpenses is null)
            return CalculationOutcome.Invalid("Gross monthly income, monthly debts, and monthly housing expenses are required.");
        if (grossMonthlyIncome <= 0) return CalculationOutcome.Invalid("Gross monthly income must be greater than zero.");
        if (monthlyDebtPayments < 0 || totalMonthlyHousingExpenses < 0) return CalculationOutcome.Invalid("Monthly debt and housing expenses cannot be negative.");
        if (grossMonthlyIncome > MaximumFinancialAmount || monthlyDebtPayments > MaximumFinancialAmount || totalMonthlyHousingExpenses > MaximumFinancialAmount) return CalculationOutcome.Invalid("Monthly income and expenses must not exceed 1,000,000,000.");
        return CalculationOutcome.Ok(decimal.Round((monthlyDebtPayments.Value + totalMonthlyHousingExpenses.Value) / grossMonthlyIncome.Value * 100m, 2, MidpointRounding.AwayFromZero));
    }

    public CalculationOutcome CalculateMonthlyPrincipalAndInterest(decimal? principal, decimal? annualInterestRate, int? termMonths)
    {
        if (principal is null || annualInterestRate is null || termMonths is null)
            return CalculationOutcome.Invalid("Loan amount, annual interest rate, and term are required.");
        if (principal <= 0) return CalculationOutcome.Invalid("Loan amount must be greater than zero.");
        if (principal > MaximumFinancialAmount) return CalculationOutcome.Invalid("Loan amount must not exceed 1,000,000,000.");
        if (annualInterestRate < 0 || annualInterestRate > 100) return CalculationOutcome.Invalid("Annual interest rate must be between 0 and 100 percent.");
        if (termMonths is < 1 or > 480) return CalculationOutcome.Invalid("Loan term must be between 1 and 480 months.");
        if (annualInterestRate == 0) return CalculationOutcome.Ok(decimal.Round(principal.Value / termMonths.Value, 2, MidpointRounding.AwayFromZero));

        var monthlyRate = annualInterestRate.Value / 100m / 12m;
        var factor = DecimalPow(1m + monthlyRate, termMonths.Value);
        var payment = principal.Value * monthlyRate * factor / (factor - 1m);
        return CalculationOutcome.Ok(decimal.Round(payment, 2, MidpointRounding.AwayFromZero));
    }

    public CalculationOutcome CalculateTotalMonthlyHousingExpenses(decimal? principalAndInterest, decimal? propertyTaxes, decimal? insurance, decimal? hoa)
    {
        if (principalAndInterest is null || propertyTaxes is null || insurance is null || hoa is null)
            return CalculationOutcome.Invalid("Principal and interest, property taxes, insurance, and HOA are required. Use zero when a component does not apply.");
        if (principalAndInterest < 0 || propertyTaxes < 0 || insurance < 0 || hoa < 0)
            return CalculationOutcome.Invalid("Monthly housing expense components cannot be negative.");
        if (principalAndInterest > MaximumFinancialAmount || propertyTaxes > MaximumFinancialAmount || insurance > MaximumFinancialAmount || hoa > MaximumFinancialAmount)
            return CalculationOutcome.Invalid("Each monthly housing expense component must not exceed 1,000,000,000.");
        return CalculationOutcome.Ok(decimal.Round(principalAndInterest.Value + propertyTaxes.Value + insurance.Value + hoa.Value, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal DecimalPow(decimal value, int exponent)
    {
        var result = 1m;
        for (var i = 0; i < exponent; i++) result *= value;
        return result;
    }
}
