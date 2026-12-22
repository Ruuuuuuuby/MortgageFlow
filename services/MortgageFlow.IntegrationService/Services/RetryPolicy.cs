using System.Net;
using Microsoft.Extensions.Options;
using MortgageFlow.IntegrationService.Domain;

namespace MortgageFlow.IntegrationService.Services;

public sealed class IntegrationWorkerOptions
{
    public int PollIntervalSeconds { get; set; } = 2;
    public int LeaseTimeoutSeconds { get; set; } = 120;
    public int MaxAttempts { get; set; } = 5;
    public int BaseRetryDelaySeconds { get; set; } = 2;
    public int MaxRetryDelaySeconds { get; set; } = 300;
    public int HttpTimeoutSeconds { get; set; } = 10;
}

public sealed class RetryPolicy(IOptions<IntegrationWorkerOptions> options)
{
    private readonly IntegrationWorkerOptions _options = options.Value;
    public static bool IsTransient(HttpStatusCode? statusCode, Exception? exception = null)
    {
        if (exception is HttpRequestException or TimeoutException or TaskCanceledException) return true;
        if (statusCode is null) return false;
        var code = (int)statusCode.Value;
        return code is 408 or 429 || code is >= 500 and <= 599;
    }

    public static bool IsRetryable(int? statusCode, bool networkFailure = false) => IsTransient(statusCode is null ? null : (HttpStatusCode)statusCode.Value, networkFailure ? new HttpRequestException() : null);
    public bool HasAttemptsRemaining(int attemptCount, int maxAttempts, int? statusCode = null, bool networkFailure = false) => attemptCount < maxAttempts && IsRetryable(statusCode, networkFailure);
    public TimeSpan GetDelay(int attemptCount, TimeSpan? retryAfter = null)
    {
        var exponent = Math.Clamp(attemptCount - 1, 0, 30);
        var seconds = Math.Min(_options.MaxRetryDelaySeconds, _options.BaseRetryDelaySeconds * Math.Pow(2, exponent));
        if (retryAfter.HasValue) seconds = Math.Clamp(retryAfter.Value.TotalSeconds, 1, _options.MaxRetryDelaySeconds);
        return TimeSpan.FromSeconds(seconds);
    }
}

public static class IdempotencyKeyGenerator
{
    public static string Create(int loanId, string callerKey)
    {
        if (loanId <= 0) throw new ArgumentOutOfRangeException(nameof(loanId));
        if (string.IsNullOrWhiteSpace(callerKey) || callerKey.Length > 200) throw new ArgumentException("Idempotency-Key must contain 1 to 200 characters.", nameof(callerKey));
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(callerKey.Trim()))).ToLowerInvariant();
        return $"loan-sync:{loanId}:{digest}";
    }
}

public sealed class IntegrationFailureException : Exception
{
    public IntegrationFailureException(string message, int? statusCode = null, TimeSpan? retryAfter = null, Exception? innerException = null) : base(message, innerException)
    {
        StatusCode = statusCode;
        RetryAfter = retryAfter;
    }
    public int? StatusCode { get; }
    public TimeSpan? RetryAfter { get; }
    public bool IsTransient => RetryPolicy.IsRetryable(StatusCode, InnerException is HttpRequestException or TimeoutException or TaskCanceledException);
}

public static class JobStateTransitions
{
    public static bool IsValid(IntegrationJobStatus from, IntegrationJobStatus to) => IntegrationJobStateMachine.CanTransition(from, to);
    public static void Apply(IntegrationJob job, IntegrationJobStatus to, DateTime now) => IntegrationJobStateMachine.Transition(job, to, now);
}
