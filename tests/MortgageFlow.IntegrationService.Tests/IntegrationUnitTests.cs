using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MortgageFlow.IntegrationService.Clients;
using MortgageFlow.IntegrationService.Contracts;
using MortgageFlow.IntegrationService.Domain;
using MortgageFlow.IntegrationService.Services;
using Xunit;

namespace MortgageFlow.IntegrationService.Tests;

public sealed class IntegrationUnitTests
{
    [Fact]
    public void StateMachine_AllowsExpectedTransitionsAndRejectsSuccessReset()
    {
        Assert.True(JobStateTransitions.IsValid(IntegrationJobStatus.Pending, IntegrationJobStatus.Processing));
        Assert.True(JobStateTransitions.IsValid(IntegrationJobStatus.Processing, IntegrationJobStatus.RetryScheduled));
        Assert.True(JobStateTransitions.IsValid(IntegrationJobStatus.DeadLettered, IntegrationJobStatus.Pending));
        Assert.False(JobStateTransitions.IsValid(IntegrationJobStatus.Succeeded, IntegrationJobStatus.Pending));
        var job = new IntegrationJob { Status = IntegrationJobStatus.Pending };
        JobStateTransitions.Apply(job, IntegrationJobStatus.Processing, DateTime.UtcNow);
        Assert.Equal(IntegrationJobStatus.Processing, job.Status);
    }

    [Theory]
    [InlineData(408, true)]
    [InlineData(429, true)]
    [InlineData(500, true)]
    [InlineData(503, true)]
    [InlineData(400, false)]
    [InlineData(401, false)]
    public void RetryPolicy_ClassifiesTransientAndPermanentResponses(int status, bool expected) => Assert.Equal(expected, RetryPolicy.IsRetryable(status));

    [Fact]
    public void RetryPolicy_UsesExponentialDelayAndBoundsAttemptBudget()
    {
        var policy = new RetryPolicy(Options.Create(new IntegrationWorkerOptions { BaseRetryDelaySeconds = 2, MaxRetryDelaySeconds = 10 }));
        Assert.Equal(TimeSpan.FromSeconds(2), policy.GetDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(4), policy.GetDelay(2));
        Assert.Equal(TimeSpan.FromSeconds(10), policy.GetDelay(8));
        Assert.Equal(TimeSpan.FromSeconds(7), policy.GetDelay(5, TimeSpan.FromSeconds(7)));
        Assert.True(policy.HasAttemptsRemaining(2, 3, 503));
        Assert.False(policy.HasAttemptsRemaining(3, 3, 503));
        Assert.False(policy.HasAttemptsRemaining(1, 3, 400));
    }

    [Fact]
    public void IdempotencyKey_IsStableForLoanAndCallerKeyAndScopedByLoan()
    {
        Assert.Equal(IdempotencyKeyGenerator.Create(7, "same-request"), IdempotencyKeyGenerator.Create(7, "same-request"));
        Assert.NotEqual(IdempotencyKeyGenerator.Create(7, "same-request"), IdempotencyKeyGenerator.Create(8, "same-request"));
        Assert.NotEqual(IdempotencyKeyGenerator.Create(7, "same-request"), IdempotencyKeyGenerator.Create(7, "another-request"));
    }

    [Fact]
    public void LoanMapper_CopiesPersistedFactsWithoutInventingFinancialInputs()
    {
        var loan = new LoanServiceLoan(7, "MF-UNIT-07", 3, "Alex Fiction", "alex@example.test", 1, "Pending", 250000m, 5.9m, 360, "1 Demo Road", DateTime.UtcNow, DateTime.UtcNow, "AQIDBAUGBwg=");
        var mapped = IntegrationJobProcessor.MapLoan(loan);
        Assert.Equal("MF-UNIT-07", mapped.LoanNumber);
        Assert.Equal(250000m, mapped.Principal);
        Assert.Equal("1 Demo Road", mapped.PropertyAddress);
        Assert.Equal("7", mapped.InternalLoanId);
    }

    [Fact]
    public async Task TokenProvider_CachesFreshTokenAndRefreshesExpiredTokenUnderGate()
    {
        var handler = new TokenHandler(300);
        var factory = new FakeHttpClientFactory(new HttpClient(handler) { BaseAddress = new Uri("http://mock.test/") });
        var provider = new EncompassTokenProvider(factory, Options.Create(new MockEncompassOptions { ClientId = "client", ClientSecret = "secret" }), NullLogger<EncompassTokenProvider>.Instance);
        var first = await provider.GetAccessTokenAsync(CancellationToken.None);
        var second = await provider.GetAccessTokenAsync(CancellationToken.None);
        Assert.Equal(first, second);
        Assert.Equal(1, handler.Count);
        provider.Invalidate(first);
        var third = await provider.GetAccessTokenAsync(CancellationToken.None);
        Assert.NotEqual(first, third);
        Assert.Equal(2, handler.Count);
    }

    [Fact]
    public async Task TokenProvider_RefreshesAnExpiredToken()
    {
        var handler = new TokenHandler(1);
        var provider = new EncompassTokenProvider(new FakeHttpClientFactory(new HttpClient(handler) { BaseAddress = new Uri("http://mock.test/") }), Options.Create(new MockEncompassOptions { ClientId = "client", ClientSecret = "secret" }), NullLogger<EncompassTokenProvider>.Instance);
        _ = await provider.GetAccessTokenAsync(CancellationToken.None);
        _ = await provider.GetAccessTokenAsync(CancellationToken.None);
        Assert.Equal(2, handler.Count);
    }

    [Fact]
    public async Task TokenProvider_ConcurrentRefreshUsesOneAuthenticationRequest()
    {
        var handler = new TokenHandler(300);
        var provider = new EncompassTokenProvider(new FakeHttpClientFactory(new HttpClient(handler) { BaseAddress = new Uri("http://mock.test/") }), Options.Create(new MockEncompassOptions { ClientId = "client", ClientSecret = "secret" }), NullLogger<EncompassTokenProvider>.Instance);
        var tokens = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => provider.GetAccessTokenAsync(CancellationToken.None)));
        Assert.All(tokens, token => Assert.Equal(tokens[0], token));
        Assert.Equal(1, handler.Count);
    }

    [Fact]
    public async Task LoanServiceClient_PropagatesCancellation()
    {
        using var client = new HttpClient(new CancelHandler()) { BaseAddress = new Uri("http://loan.test/") };
        var service = new LoanServiceClient(client);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetLoanAsync(1, "correlation", cancellation.Token));
    }

    private sealed class TokenHandler(int expiresIn) : HttpMessageHandler
    {
        public int Count { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { accessToken = $"token-{Count}", tokenType = "Bearer", expiresIn }) });
        }
    }
    private sealed class CancelHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromCanceled<HttpResponseMessage>(cancellationToken);
    }
    private sealed class FakeHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
