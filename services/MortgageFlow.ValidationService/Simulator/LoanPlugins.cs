using System.Text.Json;
using MortgageFlow.ValidationService.Calculations;
using MortgageFlow.ValidationService.Contracts;
using MortgageFlow.ValidationService.Simulator;
using MortgageFlow.ValidationService.Validation;

namespace MortgageFlow.ValidationService.Simulator;

public sealed class MortgageCalculationPlugin(MortgageCalculator calculator) : ILoanPlugin
{
    private ILoanContext? _context;
    public string Name => nameof(MortgageCalculationPlugin);
    public void Initialize(ILoanContext context)
    {
        if (_context is not null) throw new InvalidOperationException("Plugin is already initialized.");
        _context = context;
        context.FieldChange += OnFieldChange;
        context.Record($"PluginSubscribed:{Name}:FieldChange");
    }
    private void OnFieldChange(object? sender, FieldChangeEventArgs e)
    {
        var context = _context!;
        context.Record($"PluginStarted:{Name}:{e.FieldName}");
        var loan = context.Snapshot;
        var payment = calculator.CalculateMonthlyPrincipalAndInterest(loan.LoanAmount, loan.AnnualInterestRate, loan.LoanTermMonths);
        var ltv = calculator.CalculateLtv(loan.LoanAmount, loan.PropertyValue);
        var housing = calculator.CalculateTotalMonthlyHousingExpenses(payment.Value, loan.MonthlyPropertyTaxes, loan.MonthlyInsurance, loan.MonthlyHoa);
        var dti = calculator.CalculateDti(loan.GrossMonthlyIncome, loan.MonthlyDebtPayments, housing.Value);
        context.SetCalculatedField("CX.DEMO.LTV", ltv.Value);
        context.SetCalculatedField("CX.DEMO.MONTHLYPAYMENT", payment.Value);
        context.SetCalculatedField("CX.DEMO.DTI", dti.Value);
        context.SetCalculatedField("CX.DEMO.VALIDATIONSTATUS", "NOT_EVALUATED");
        context.Record($"PluginCompleted:{Name}:{e.FieldName}");
    }
    public void Dispose()
    {
        if (_context is not null) { _context.FieldChange -= OnFieldChange; _context.Record($"PluginUnsubscribed:{Name}:FieldChange"); _context = null; }
    }
}

public sealed class LoanValidationPlugin(LoanValidationEngine engine) : ILoanPlugin
{
    private ILoanContext? _context;
    public string Name => nameof(LoanValidationPlugin);
    public void Initialize(ILoanContext context)
    {
        if (_context is not null) throw new InvalidOperationException("Plugin is already initialized.");
        _context = context;
        context.BeforeCommit += OnBeforeCommit;
        context.Record($"PluginSubscribed:{Name}:BeforeCommit");
    }
    private void OnBeforeCommit(object? sender, BeforeCommitEventArgs e)
    {
        var context = _context!;
        context.Record($"PluginStarted:{Name}:BeforeCommit");
        e.Validation = engine.Evaluate(context.Snapshot);
        e.Cancel = !e.Validation.CanCommit;
        context.SetCalculatedField("CX.DEMO.VALIDATIONSTATUS", e.Cancel ? "BLOCKED" : e.Validation.Status.ToUpperInvariant());
        context.Record($"PluginCompleted:{Name}:BeforeCommit:{(e.Cancel ? "Cancel" : "Continue")}");
    }
    public void Dispose()
    {
        if (_context is not null) { _context.BeforeCommit -= OnBeforeCommit; _context.Record($"PluginUnsubscribed:{Name}:BeforeCommit"); _context = null; }
    }
}

public sealed class SimulatorService(MortgageCalculator calculator, LoanValidationEngine engine)
{
    public SimulatorResponse FieldChange(SimulatorFieldChangeRequest request)
    {
        var loan = new SimulatedLoan(request.Loan);
        using var calculationPlugin = new MortgageCalculationPlugin(calculator);
        calculationPlugin.Initialize(loan);
        var value = ParseValue(request.FieldName, request.Value);
        loan.ChangeField(request.FieldName, value);
        calculationPlugin.Dispose();
        return new SimulatorResponse(true, loan.Snapshot, null, new Dictionary<string, object?>(loan.CustomFields), loan.EventTrace.ToArray());
    }

    public SimulatorResponse BeforeCommit(SimulatorBeforeCommitRequest request)
    {
        var loan = new SimulatedLoan(request.Loan);
        using var calculationPlugin = new MortgageCalculationPlugin(calculator);
        using var validationPlugin = new LoanValidationPlugin(engine);
        calculationPlugin.Initialize(loan);
        validationPlugin.Initialize(loan);
        loan.Recalculate();
        var result = loan.Commit();
        validationPlugin.Dispose();
        calculationPlugin.Dispose();
        return new SimulatorResponse(!result.Cancel, loan.Snapshot, result.Validation, new Dictionary<string, object?>(loan.CustomFields), loan.EventTrace.ToArray());
    }

    private static object? ParseValue(string fieldName, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (fieldName.Equals("LoanNumber", StringComparison.OrdinalIgnoreCase) || fieldName.Equals("BorrowerName", StringComparison.OrdinalIgnoreCase))
        {
            if (value.ValueKind != JsonValueKind.String) throw new ArgumentException("This field requires a string value.");
            return value.GetString();
        }
        if (fieldName.Equals("LoanTermMonths", StringComparison.OrdinalIgnoreCase) || fieldName.Equals("CreditScore", StringComparison.OrdinalIgnoreCase))
        {
            if (!value.TryGetInt32(out var integer)) throw new ArgumentException("This field requires an integer value.");
            return integer;
        }
        if (!value.TryGetDecimal(out var number)) throw new ArgumentException("This field requires a decimal number.");
        return number;
    }
}
