using System.Net;
using System.Net.Http.Json;
using MortgageFlow.IntegrationService.Contracts;
using MortgageFlow.IntegrationService.Services;

namespace MortgageFlow.IntegrationService.Clients;

public interface ILoanServiceClient
{
    Task<LoanServiceLoan> GetLoanAsync(int loanId, string correlationId, CancellationToken cancellationToken);
}

public sealed class LoanServiceClient(HttpClient client) : ILoanServiceClient
{
    public async Task<LoanServiceLoan> GetLoanAsync(int loanId, string correlationId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/loans/{loanId}");
        request.Headers.TryAddWithoutValidation("X-Correlation-ID", correlationId);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) throw Failure(response.StatusCode, response.Headers.RetryAfter);
        return await response.Content.ReadFromJsonAsync<LoanServiceLoan>(cancellationToken: cancellationToken)
            ?? throw new IntegrationFailureException("Loan Service returned an empty loan response.", (int)response.StatusCode);
    }

    private static IntegrationFailureException Failure(HttpStatusCode code, System.Net.Http.Headers.RetryConditionHeaderValue? retryAfter)
    {
        var delay = retryAfter?.Delta ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        return new IntegrationFailureException($"Loan Service returned HTTP {(int)code}.", (int)code, delay);
    }
}
