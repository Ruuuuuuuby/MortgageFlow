using MortgageFlow.LoanService.Domain;

namespace MortgageFlow.LoanService.Contracts;

public sealed record OutboxMessageResponse(long Id, Guid EventId, string EventType, int AggregateId, long AggregateVersion, OutboxStatus Status, int AttemptCount, int MaxAttempts, DateTime? NextRetryAt, DateTime CreatedAt, DateTime UpdatedAt, DateTime? ProcessedAt, string? LastError, string CorrelationId, string? LeaseOwner, DateTime? LeaseExpiresAt);
public sealed record OutboxMessageListResponse(IReadOnlyList<OutboxMessageResponse> Items, int Page, int PageSize, int TotalCount);
public sealed record OutboxStatisticsResponse(int Pending, int Processing, int RetryScheduled, int Published, int DeadLettered, int Total);
