using System.Net.Http.Json;
using System.Text.Json.Serialization;
using MortgageFlow.LoanService.Contracts;

namespace MortgageFlow.LoanService.Services;

public interface ILoanValidationClient
{
    Task<LoanValidationResultDto> ValidateAsync(LoanResponse loan, ValidateLoanRequest inputs, CancellationToken cancellationToken);
}

public sealed class ValidationServiceUnavailableException(string message, Exception? innerException = null) : Exception(message, innerException);

public sealed class LoanValidationClient(HttpClient httpClient, ILogger<LoanValidationClient> logger) : ILoanValidationClient
{
    public async Task<LoanValidationResultDto> ValidateAsync(LoanResponse loan, ValidateLoanRequest inputs, CancellationToken cancellationToken)
    {
        var payload = new ValidationServiceRequest
        {
            LoanNumber = loan.LoanNumber,
            BorrowerName = loan.BorrowerName,
            LoanAmount = loan.Principal,
            PropertyValue = inputs.PropertyValue,
            GrossMonthlyIncome = inputs.GrossMonthlyIncome,
            MonthlyDebtPayments = inputs.MonthlyDebtPayments,
            MonthlyPropertyTaxes = inputs.MonthlyPropertyTaxes,
            MonthlyInsurance = inputs.MonthlyInsurance,
            MonthlyHoa = inputs.MonthlyHoa,
            AnnualInterestRate = loan.InterestRate,
            LoanTermMonths = loan.TermMonths,
            CreditScore = inputs.CreditScore
        };
        try
        {
            using var response = await httpClient.PostAsJsonAsync("api/validation/evaluate", payload, cancellationToken);
            if ((int)response.StatusCode >= 500) throw new ValidationServiceUnavailableException($"Validation Service returned HTTP {(int)response.StatusCode}.");
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<ValidationServiceResponse>(cancellationToken: cancellationToken)
                ?? throw new ValidationServiceUnavailableException("Validation Service returned an empty response.");
            return new LoanValidationResultDto(body.CanCommit, body.Status, body.Issues.Select(x => new ValidationIssueDto(x.RuleId, x.Message, x.Severity.ToString(), x.Field)).ToArray(), new LoanValidationCalculationsDto(body.Calculations.LoanToValuePercent, body.Calculations.DebtToIncomePercent, body.Calculations.MonthlyPrincipalAndInterest, body.Calculations.TotalMonthlyHousingExpenses));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (TaskCanceledException ex) { logger.LogWarning("Validation Service request timed out for loan {LoanNumber}", loan.LoanNumber); throw new ValidationServiceUnavailableException("Validation Service timed out.", ex); }
        catch (HttpRequestException ex) { logger.LogWarning(ex, "Validation Service is unavailable for loan {LoanNumber}", loan.LoanNumber); throw new ValidationServiceUnavailableException("Validation Service is unavailable.", ex); }
    }

    private sealed record ValidationServiceRequest
    {
        public string LoanNumber { get; init; } = string.Empty;
        public string BorrowerName { get; init; } = string.Empty;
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
    private sealed record ValidationServiceResponse(bool CanCommit, string Status, ValidationIssueResponse[] Issues, CalculationResponse Calculations);
    private sealed record ValidationIssueResponse(string RuleId, string Message, [property: JsonConverter(typeof(JsonStringEnumConverter))] ValidationSeverityWire Severity, string? Field);
    private enum ValidationSeverityWire { Error, Warning, Information }
    private sealed record CalculationResponse(decimal? LoanToValuePercent, decimal? DebtToIncomePercent, decimal? MonthlyPrincipalAndInterest, decimal? TotalMonthlyHousingExpenses);
}
