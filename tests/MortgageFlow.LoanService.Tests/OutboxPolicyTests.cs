using Microsoft.Extensions.Options;
using MortgageFlow.LoanService.Domain;
using MortgageFlow.LoanService.Services;

namespace MortgageFlow.LoanService.Tests;

public sealed class OutboxPolicyTests
{
    [Fact]
    public void State_machine_allows_dispatch_and_retry_but_published_is_terminal()
    {
        var row = new OutboxMessage();
        OutboxStateMachine.Transition(row, OutboxStatus.Processing, DateTime.UtcNow);
        OutboxStateMachine.Transition(row, OutboxStatus.RetryScheduled, DateTime.UtcNow);
        OutboxStateMachine.Transition(row, OutboxStatus.Processing, DateTime.UtcNow);
        OutboxStateMachine.Transition(row, OutboxStatus.Published, DateTime.UtcNow);
        Assert.False(OutboxStateMachine.CanTransition(OutboxStatus.Published, OutboxStatus.Pending));
        Assert.Throws<InvalidOperationException>(() => OutboxStateMachine.Transition(row, OutboxStatus.Pending, DateTime.UtcNow));
    }

    [Theory]
    [InlineData(408, true)]
    [InlineData(429, true)]
    [InlineData(503, true)]
    [InlineData(400, false)]
    public void Retry_classification_is_bounded_and_client_errors_are_permanent(int status, bool expected)
    {
        var policy = new OutboxRetryPolicy(Options.Create(new OutboxDispatcherOptions { MaxAttempts = 3, BaseRetryDelaySeconds = 2, MaxRetryDelaySeconds = 30 }));
        Assert.Equal(expected, OutboxRetryPolicy.IsTransient(status));
        Assert.Equal(expected, policy.HasAttemptsRemaining(1, 3, status));
        Assert.False(policy.HasAttemptsRemaining(3, 3, status));
    }

    [Fact]
    public void Backoff_is_exponential_bounded_and_honors_retry_after()
    {
        var policy = new OutboxRetryPolicy(Options.Create(new OutboxDispatcherOptions { BaseRetryDelaySeconds = 2, MaxRetryDelaySeconds = 10 }));
        Assert.Equal(TimeSpan.FromSeconds(2), policy.Delay(1));
        Assert.Equal(TimeSpan.FromSeconds(4), policy.Delay(2));
        Assert.Equal(TimeSpan.FromSeconds(10), policy.Delay(10));
        Assert.Equal(TimeSpan.FromSeconds(7), policy.Delay(1, TimeSpan.FromSeconds(7)));
    }
}
