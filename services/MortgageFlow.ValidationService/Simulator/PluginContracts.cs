using MortgageFlow.ValidationService.Contracts;

namespace MortgageFlow.ValidationService.Simulator;

public sealed class FieldChangeEventArgs(string fieldName, object? previousValue, object? currentValue) : EventArgs
{
    public string FieldName { get; } = fieldName;
    public object? PreviousValue { get; } = previousValue;
    public object? CurrentValue { get; } = currentValue;
}

public sealed class BeforeCommitEventArgs : EventArgs
{
    public bool Cancel { get; set; }
    public ValidationResponse? Validation { get; set; }
}

public interface ILoanContext
{
    event EventHandler<FieldChangeEventArgs>? FieldChange;
    event EventHandler<BeforeCommitEventArgs>? BeforeCommit;
    LoanValidationRequest Snapshot { get; }
    IReadOnlyDictionary<string, object?> CustomFields { get; }
    IReadOnlyList<string> EventTrace { get; }
    object? GetField(string name);
    void ChangeField(string name, object? value);
    void SetCalculatedField(string name, object? value);
    BeforeCommitEventArgs Commit();
    void Record(string message);
}

public interface ILoanPlugin : IDisposable
{
    string Name { get; }
    void Initialize(ILoanContext context);
}

public sealed class SimulatedLoan : ILoanContext
{
    private readonly Dictionary<string, object?> _fields;
    private readonly Dictionary<string, object?> _customFields = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _trace = [];
    private bool _raisingFieldChange;
    public event EventHandler<FieldChangeEventArgs>? FieldChange;
    public event EventHandler<BeforeCommitEventArgs>? BeforeCommit;
    public IReadOnlyDictionary<string, object?> CustomFields => _customFields;
    public IReadOnlyList<string> EventTrace => _trace;
    public LoanValidationRequest Snapshot => new()
    {
        LoanNumber = (string?)_fields["LoanNumber"], BorrowerName = (string?)_fields["BorrowerName"],
        LoanAmount = (decimal?)_fields["LoanAmount"], PropertyValue = (decimal?)_fields["PropertyValue"],
        GrossMonthlyIncome = (decimal?)_fields["GrossMonthlyIncome"], MonthlyDebtPayments = (decimal?)_fields["MonthlyDebtPayments"],
        MonthlyPropertyTaxes = (decimal?)_fields["MonthlyPropertyTaxes"], MonthlyInsurance = (decimal?)_fields["MonthlyInsurance"], MonthlyHoa = (decimal?)_fields["MonthlyHoa"],
        AnnualInterestRate = (decimal?)_fields["AnnualInterestRate"], LoanTermMonths = (int?)_fields["LoanTermMonths"], CreditScore = (int?)_fields["CreditScore"]
    };

    public SimulatedLoan(LoanValidationRequest input)
    {
        _fields = new(StringComparer.OrdinalIgnoreCase)
        {
            ["LoanNumber"] = input.LoanNumber, ["BorrowerName"] = input.BorrowerName,
            ["LoanAmount"] = input.LoanAmount, ["PropertyValue"] = input.PropertyValue,
            ["GrossMonthlyIncome"] = input.GrossMonthlyIncome, ["MonthlyDebtPayments"] = input.MonthlyDebtPayments,
            ["MonthlyPropertyTaxes"] = input.MonthlyPropertyTaxes, ["MonthlyInsurance"] = input.MonthlyInsurance, ["MonthlyHoa"] = input.MonthlyHoa,
            ["AnnualInterestRate"] = input.AnnualInterestRate, ["LoanTermMonths"] = input.LoanTermMonths, ["CreditScore"] = input.CreditScore
        };
    }

    public object? GetField(string name) => _fields.TryGetValue(name, out var value) ? value : throw new ArgumentException($"Unknown simulated loan field '{name}'.", nameof(name));

    public void ChangeField(string name, object? value)
    {
        if (!_fields.TryGetValue(name, out var previous)) throw new ArgumentException($"Unknown simulated loan field '{name}'.", nameof(name));
        if (_raisingFieldChange) return;
        _fields[name] = value;
        _trace.Add($"FieldChange:{name}");
        _raisingFieldChange = true;
        try { FieldChange?.Invoke(this, new FieldChangeEventArgs(name, previous, value)); }
        finally { _raisingFieldChange = false; }
    }

    public void SetCalculatedField(string name, object? value)
    {
        if (!name.StartsWith("CX.DEMO.", StringComparison.Ordinal)) throw new ArgumentException("Calculated fields must use the CX.DEMO namespace.", nameof(name));
        _customFields[name] = value;
        _trace.Add($"CustomFieldUpdated:{name}");
    }

    public BeforeCommitEventArgs Commit()
    {
        _trace.Add("BeforeCommit:Started");
        var args = new BeforeCommitEventArgs();
        BeforeCommit?.Invoke(this, args);
        _trace.Add(args.Cancel ? "BeforeCommit:Cancelled" : "BeforeCommit:Allowed");
        return args;
    }

    public void Recalculate() => ChangeField("LoanAmount", _fields["LoanAmount"]);
    public void Record(string message) => _trace.Add(message);
}
