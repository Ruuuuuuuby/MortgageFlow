using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MortgageFlow.IntegrationService.Contracts;
using MortgageFlow.IntegrationService.Services;

namespace MortgageFlow.IntegrationService.Clients;

public sealed class MockEncompassOptions
{
    public string BaseUrl { get; set; } = "http://mock-encompass-service:8080";
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public int RequestTimeoutSeconds { get; set; } = 8;
}

public interface IEncompassTokenProvider
{
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken);
    void Invalidate(string token);
}

public sealed class EncompassTokenProvider(IHttpClientFactory clients, Microsoft.Extensions.Options.IOptions<MockEncompassOptions> options, ILogger<EncompassTokenProvider> logger) : IEncompassTokenProvider
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTimeOffset _expiresAt;

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        if (IsFresh()) return _token!;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (IsFresh()) return _token!;
            var client = clients.CreateClient("MockEncompassAuth");
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = options.Value.ClientId,
                ["client_secret"] = options.Value.ClientSecret
            });
            using var response = await client.PostAsync("oauth/token", content, cancellationToken);
            if (!response.IsSuccessStatusCode) throw new IntegrationFailureException($"Mock Encompass token endpoint returned HTTP {(int)response.StatusCode}.", (int)response.StatusCode, GetRetryAfter(response));
            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken: cancellationToken)
                ?? throw new IntegrationFailureException("Mock Encompass returned an invalid token response.", (int)response.StatusCode);
            _token = token.AccessToken;
            _expiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(1, token.ExpiresIn));
            logger.LogDebug("Cached a mock Encompass access token until {ExpiresAt}", _expiresAt);
            return _token;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (TaskCanceledException ex) { throw new IntegrationFailureException("Mock Encompass authentication timed out.", innerException: ex); }
        catch (HttpRequestException ex) { throw new IntegrationFailureException("Mock Encompass authentication is unavailable.", innerException: ex); }
        finally { _gate.Release(); }
    }

    public void Invalidate(string token) { if (string.Equals(_token, token, StringComparison.Ordinal)) _expiresAt = DateTimeOffset.MinValue; }
    private bool IsFresh() => _token is not null && _expiresAt > DateTimeOffset.UtcNow.AddSeconds(20);
    private static TimeSpan? GetRetryAfter(HttpResponseMessage response) => response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
    private sealed record TokenResponse(string AccessToken, string TokenType, int ExpiresIn);
}

public interface IEncompassClient
{
    Task<ExternalLoanResponse> CreateLoanAsync(ExternalLoanRequest loan, string idempotencyKey, string correlationId, CancellationToken cancellationToken);
    Task<ExternalLoanResponse> GetLoanAsync(string externalLoanId, string correlationId, CancellationToken cancellationToken);
    Task<ExternalLoanResponse> UpdateLoanAsync(string externalLoanId, ExternalLoanRequest loan, string correlationId, CancellationToken cancellationToken);
    Task<ExternalBorrowerResponse> GetBorrowerAsync(string externalLoanId, string correlationId, CancellationToken cancellationToken);
    Task<ExternalBorrowerResponse> UpdateBorrowerAsync(string externalLoanId, ExternalBorrowerUpdateRequest borrower, string correlationId, CancellationToken cancellationToken);
    Task<ExternalDocumentMetadataResponse> CreateDocumentMetadataAsync(string externalLoanId, ExternalDocumentMetadataRequest document, string correlationId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ExternalDocumentMetadataResponse>> GetDocumentMetadataAsync(string externalLoanId, string correlationId, CancellationToken cancellationToken);
}

public sealed class EncompassClient(HttpClient client, IEncompassTokenProvider tokens) : IEncompassClient
{
    public Task<ExternalLoanResponse> CreateLoanAsync(ExternalLoanRequest loan, string idempotencyKey, string correlationId, CancellationToken ct) => SendAsync<ExternalLoanResponse>(HttpMethod.Post, "api/loans", loan, idempotencyKey, correlationId, ct);
    public Task<ExternalLoanResponse> GetLoanAsync(string id, string correlationId, CancellationToken ct) => SendAsync<ExternalLoanResponse>(HttpMethod.Get, $"api/loans/{Uri.EscapeDataString(id)}", null, null, correlationId, ct);
    public Task<ExternalLoanResponse> UpdateLoanAsync(string id, ExternalLoanRequest loan, string correlationId, CancellationToken ct) => SendAsync<ExternalLoanResponse>(HttpMethod.Put, $"api/loans/{Uri.EscapeDataString(id)}", loan, null, correlationId, ct);
    public Task<ExternalBorrowerResponse> GetBorrowerAsync(string id, string correlationId, CancellationToken ct) => SendAsync<ExternalBorrowerResponse>(HttpMethod.Get, $"api/loans/{Uri.EscapeDataString(id)}/borrower", null, null, correlationId, ct);
    public Task<ExternalBorrowerResponse> UpdateBorrowerAsync(string id, ExternalBorrowerUpdateRequest borrower, string correlationId, CancellationToken ct) => SendAsync<ExternalBorrowerResponse>(HttpMethod.Put, $"api/loans/{Uri.EscapeDataString(id)}/borrower", borrower, null, correlationId, ct);
    public Task<ExternalDocumentMetadataResponse> CreateDocumentMetadataAsync(string id, ExternalDocumentMetadataRequest document, string correlationId, CancellationToken ct) => SendAsync<ExternalDocumentMetadataResponse>(HttpMethod.Post, $"api/loans/{Uri.EscapeDataString(id)}/documents", document, null, correlationId, ct);
    public Task<IReadOnlyList<ExternalDocumentMetadataResponse>> GetDocumentMetadataAsync(string id, string correlationId, CancellationToken ct) => SendListAsync($"api/loans/{Uri.EscapeDataString(id)}/documents", correlationId, ct);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? payload, string? idempotencyKey, string correlationId, CancellationToken ct)
    {
        for (var authRetry = 0; authRetry < 2; authRetry++)
        {
            var token = await tokens.GetAccessTokenAsync(ct);
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.TryAddWithoutValidation("X-Correlation-ID", correlationId);
            if (idempotencyKey is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
            if (payload is not null) request.Content = JsonContent.Create(payload);
            try
            {
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.StatusCode == HttpStatusCode.Unauthorized && authRetry == 0) { tokens.Invalidate(token); continue; }
                if (!response.IsSuccessStatusCode) throw ResponseFailure(response);
                var body = await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct)
                    ?? throw new IntegrationFailureException("Mock Encompass returned an empty response.", (int)response.StatusCode);
                if (body is ExternalLoanResponse externalLoan) return (T)(object)(externalLoan with { ResponseStatusCode = (int)response.StatusCode });
                return body;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (TaskCanceledException ex) { throw new IntegrationFailureException("Mock Encompass request timed out.", innerException: ex); }
            catch (HttpRequestException ex) { throw new IntegrationFailureException("Mock Encompass is unavailable.", innerException: ex); }
        }
        throw new IntegrationFailureException("Mock Encompass authorization failed.", 401);
    }

    private async Task<IReadOnlyList<ExternalDocumentMetadataResponse>> SendListAsync(string path, string correlationId, CancellationToken ct)
    {
        for (var retry = 0; retry < 2; retry++)
        {
            var token = await tokens.GetAccessTokenAsync(ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.TryAddWithoutValidation("X-Correlation-ID", correlationId);
            try
            {
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.StatusCode == HttpStatusCode.Unauthorized && retry == 0) { tokens.Invalidate(token); continue; }
                if (!response.IsSuccessStatusCode) throw ResponseFailure(response);
                return await response.Content.ReadFromJsonAsync<List<ExternalDocumentMetadataResponse>>(cancellationToken: ct) ?? [];
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (TaskCanceledException ex) { throw new IntegrationFailureException("Mock Encompass request timed out.", innerException: ex); }
            catch (HttpRequestException ex) { throw new IntegrationFailureException("Mock Encompass is unavailable.", innerException: ex); }
        }
        throw new IntegrationFailureException("Mock Encompass authorization failed.", 401);
    }

    private static IntegrationFailureException ResponseFailure(HttpResponseMessage response)
    {
        var delay = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        return new IntegrationFailureException($"Mock Encompass returned HTTP {(int)response.StatusCode}.", (int)response.StatusCode, delay);
    }
}
