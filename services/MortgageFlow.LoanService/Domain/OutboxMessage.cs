namespace MortgageFlow.LoanService.Domain;

public enum OutboxStatus { Pending, Processing, RetryScheduled, Published, DeadLettered }

public sealed class OutboxMessage
{
    public long Id { get; set; }
    public Guid EventId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public int AggregateId { get; set; }
    public long AggregateVersion { get; set; }
    public string Payload { get; set; } = string.Empty;
    public OutboxStatus Status { get; set; } = OutboxStatus.Pending;
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; }
    public DateTime? NextRetryAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAt { get; set; }
    public string? LastError { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public string? LeaseOwner { get; set; }
    public Guid? ClaimToken { get; set; }
    public DateTime? LeaseExpiresAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public static class OutboxStateMachine
{
    private static readonly IReadOnlyDictionary<OutboxStatus, OutboxStatus[]> Allowed = new Dictionary<OutboxStatus, OutboxStatus[]>
    {
        [OutboxStatus.Pending] = [OutboxStatus.Processing, OutboxStatus.DeadLettered],
        [OutboxStatus.Processing] = [OutboxStatus.Published, OutboxStatus.RetryScheduled, OutboxStatus.DeadLettered],
        [OutboxStatus.RetryScheduled] = [OutboxStatus.Processing, OutboxStatus.DeadLettered],
        [OutboxStatus.Published] = [],
        [OutboxStatus.DeadLettered] = [OutboxStatus.Pending]
    };
    public static bool CanTransition(OutboxStatus from, OutboxStatus to) => Allowed[from].Contains(to);
    public static void Transition(OutboxMessage message, OutboxStatus next, DateTime now)
    {
        if (!CanTransition(message.Status, next)) throw new InvalidOperationException($"Invalid outbox transition: {message.Status} -> {next}.");
        message.Status = next; message.UpdatedAt = now;
        if (next == OutboxStatus.Published) message.ProcessedAt = now;
        else if (next is OutboxStatus.Pending or OutboxStatus.Processing or OutboxStatus.RetryScheduled) message.ProcessedAt = null;
    }
}
