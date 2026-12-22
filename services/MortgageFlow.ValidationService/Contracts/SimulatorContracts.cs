using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace MortgageFlow.ValidationService.Contracts;

public sealed record SimulatorFieldChangeRequest([Required] LoanValidationRequest Loan, [Required] string FieldName, JsonElement Value);
public sealed record SimulatorBeforeCommitRequest([Required] LoanValidationRequest Loan);
public sealed record SimulatorResponse(bool CanCommit, LoanValidationRequest Loan, ValidationResponse? Validation, IReadOnlyDictionary<string, object?> CustomFields, IReadOnlyList<string> EventTrace);
