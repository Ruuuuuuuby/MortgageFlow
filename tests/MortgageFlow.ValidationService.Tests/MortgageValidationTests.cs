using System.Text.Json;
using Microsoft.Extensions.Options;
using MortgageFlow.ValidationService.Calculations;
using MortgageFlow.ValidationService.Contracts;
using MortgageFlow.ValidationService.Simulator;
using MortgageFlow.ValidationService.Validation;
using Xunit;

namespace MortgageFlow.ValidationService.Tests;

public sealed class MortgageValidationTests
{
    private readonly MortgageCalculator _calculator = new();
    private static LoanValidationRequest ValidLoan() => new()
    {
        LoanNumber = "MF-TEST-01", BorrowerName = "Fictional Borrower", LoanAmount = 400000m, PropertyValue = 500000m,
        GrossMonthlyIncome = 12000m, MonthlyDebtPayments = 500m, MonthlyPropertyTaxes = 400m, MonthlyInsurance = 120m, MonthlyHoa = 0m,
        AnnualInterestRate = 6m, LoanTermMonths = 360, CreditScore = 700
    };

    private LoanValidationEngine Engine() => new(new ILoanValidationRule[]
    {
        new RequiredFieldsRule(), new LoanAmountRule(), new IncomeRule(), new FinancialInputsRule(),
        new DtiRule(_calculator, Options.Create(new ValidationThresholds())),
        new LtvRule(_calculator, Options.Create(new ValidationThresholds())),
        new CreditScoreRule(Options.Create(new ValidationThresholds())), new InformationRule()
    }, _calculator);

    [Fact]
    public void Ltv_IsLoanDividedByPropertyValue()
    {
        var result = _calculator.CalculateLtv(400000m, 500000m);
        Assert.True(result.Success);
        Assert.Equal(80m, result.Value);
    }

    [Fact]
    public void Dti_IncludesMonthlyHousingExpenses()
    {
        var result = _calculator.CalculateDti(10000m, 500m, 2500m);
        Assert.True(result.Success);
        Assert.Equal(30m, result.Value);
    }

    [Fact]
    public void Payment_UsesDecimalZeroInterestFormula()
    {
        var result = _calculator.CalculateMonthlyPrincipalAndInterest(120000m, 0m, 360);
        Assert.True(result.Success);
        Assert.Equal(333.33m, result.Value);
    }

    [Fact]
    public void Payment_UsesAmortizationFormulaForInterest()
    {
        var result = _calculator.CalculateMonthlyPrincipalAndInterest(300000m, 6m, 360);
        Assert.True(result.Success);
        Assert.Equal(1798.65m, result.Value);
    }

    [Theory]
    [InlineData(0, 100000)]
    [InlineData(100000, 0)]
    public void Ltv_RejectsZeroDenominatorsOrAmounts(decimal loan, decimal propertyValue)
    {
        Assert.False(_calculator.CalculateLtv(loan, propertyValue).Success);
    }

    [Fact]
    public void Dti_RejectsZeroIncomeAndMissingValues()
    {
        Assert.False(_calculator.CalculateDti(0m, 0m, 0m).Success);
        Assert.False(_calculator.CalculateDti(null, 0m, 0m).Success);
    }

    [Theory]
    [InlineData(0, 6, 360)]
    [InlineData(100000, -1, 360)]
    [InlineData(100000, 6, 0)]
    [InlineData(100000, 6, 481)]
    public void Payment_RejectsInvalidInputs(decimal principal, decimal rate, int term)
    {
        Assert.False(_calculator.CalculateMonthlyPrincipalAndInterest(principal, rate, term).Success);
    }

    [Fact]
    public void Validation_BlocksMissingRequiredInputs()
    {
        var response = Engine().Evaluate(ValidLoan() with { GrossMonthlyIncome = null });
        Assert.False(response.CanCommit);
        Assert.Contains(response.Issues, x => x.RuleId == "required-fields" && x.Field == "grossMonthlyIncome" && x.Severity == ValidationSeverity.Error);
    }

    [Fact]
    public void Validation_WarnsForDtiLtvAndLowCreditScore()
    {
        var response = Engine().Evaluate(ValidLoan() with { PropertyValue = 400000m, GrossMonthlyIncome = 6000m, CreditScore = 610 });
        Assert.True(response.CanCommit);
        Assert.Contains(response.Issues, x => x.RuleId == "dti" && x.Severity == ValidationSeverity.Warning);
        Assert.Contains(response.Issues, x => x.RuleId == "ltv" && x.Severity == ValidationSeverity.Warning);
        Assert.Contains(response.Issues, x => x.RuleId == "credit-score" && x.Severity == ValidationSeverity.Warning);
    }

    [Fact]
    public void FieldChange_RecalculatesCustomFields()
    {
        var simulator = new SimulatorService(_calculator, Engine());
        using var value = JsonDocument.Parse("450000");
        var response = simulator.FieldChange(new SimulatorFieldChangeRequest(ValidLoan(), "LoanAmount", value.RootElement));
        Assert.Equal(90m, response.CustomFields["CX.DEMO.LTV"]);
        Assert.IsType<decimal>(response.CustomFields["CX.DEMO.MONTHLYPAYMENT"]);
        Assert.Contains(response.EventTrace, x => x == "CustomFieldUpdated:CX.DEMO.DTI");
        Assert.Contains(response.EventTrace, x => x == "PluginUnsubscribed:MortgageCalculationPlugin:FieldChange");
    }

    [Fact]
    public void BeforeCommit_CancelsBlockingErrors()
    {
        var response = new SimulatorService(_calculator, Engine()).BeforeCommit(new SimulatorBeforeCommitRequest(ValidLoan() with { LoanAmount = null }));
        Assert.False(response.CanCommit);
        Assert.Equal("BLOCKED", response.CustomFields["CX.DEMO.VALIDATIONSTATUS"]);
        Assert.Contains("BeforeCommit:Cancelled", response.EventTrace);
    }

    [Fact]
    public void BeforeCommit_AllowsWarningsAndProvidesOrderedTrace()
    {
        var response = new SimulatorService(_calculator, Engine()).BeforeCommit(new SimulatorBeforeCommitRequest(ValidLoan() with { CreditScore = 600 }));
        Assert.True(response.CanCommit);
        Assert.Contains(response.Validation!.Issues, x => x.Severity == ValidationSeverity.Warning);
        Assert.Equal("REVIEWRECOMMENDED", response.CustomFields["CX.DEMO.VALIDATIONSTATUS"]);
        var trace = response.EventTrace.ToArray();
        Assert.True(Array.IndexOf(trace, "BeforeCommit:Started") < Array.IndexOf(trace, "PluginStarted:LoanValidationPlugin:BeforeCommit"));
    }

    [Fact]
    public void FieldChange_DoesNotRecursivelyRaiseEvents()
    {
        using var value = JsonDocument.Parse("410000");
        var response = new SimulatorService(_calculator, Engine()).FieldChange(new SimulatorFieldChangeRequest(ValidLoan(), "LoanAmount", value.RootElement));
        Assert.Single(response.EventTrace, x => x == "FieldChange:LoanAmount");
        Assert.Single(response.EventTrace, x => x.StartsWith("PluginStarted:MortgageCalculationPlugin", StringComparison.Ordinal));
    }
}
