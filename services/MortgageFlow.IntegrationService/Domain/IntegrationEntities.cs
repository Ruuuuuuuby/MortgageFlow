namespace MortgageFlow.IntegrationService.Domain;

public enum IntegrationJobStatus { Pending, Processing, RetryScheduled, Succeeded, DeadLettered }

public sealed class IntegrationJob
{
    public long Id { get; set; }
    public int LoanId { get; set; }
    public string LoanNumber { get; set; } = string.Empty;
    public string OperationType { get; set; } = "LoanSync";
    public IntegrationJobStatus Status { get; set; } = IntegrationJobStatus.Pending;
    public string IdempotencyKey { get; set; } = string.Empty;
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; }
    public DateTime? NextRetryAt { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public string CorrelationId { get; set; } = string.Empty;
    public long? AggregateVersion { get; set; }
    public Guid? ClaimToken { get; set; }
    public DateTime? LeaseExpiresAt { get; set; }
    public ICollection<IntegrationAttempt> Attempts { get; set; } = new List<IntegrationAttempt>();
}

public sealed class IntegrationAttempt
{
    public long Id { get; set; }
    public long IntegrationJobId { get; set; }
    public IntegrationJob IntegrationJob { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public int? HttpStatusCode { get; set; }
    public string? Result { get; set; }
    public string? SanitizedErrorMessage { get; set; }
}

public sealed class ExternalLoanMapping
{
    public long Id { get; set; }
    public int InternalLoanId { get; set; }
    public string ExternalLoanId { get; set; } = string.Empty;
    public long? LastSyncedVersion { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public static class IntegrationJobStateMachine
{
    private static readonly IReadOnlyDictionary<IntegrationJobStatus, IntegrationJobStatus[]> Allowed = new Dictionary<IntegrationJobStatus, IntegrationJobStatus[]>
    {
        [IntegrationJobStatus.Pending] = [IntegrationJobStatus.Processing, IntegrationJobStatus.DeadLettered],
        [IntegrationJobStatus.Processing] = [IntegrationJobStatus.Succeeded, IntegrationJobStatus.RetryScheduled, IntegrationJobStatus.DeadLettered],
        [IntegrationJobStatus.RetryScheduled] = [IntegrationJobStatus.Processing, IntegrationJobStatus.DeadLettered],
        [IntegrationJobStatus.Succeeded] = [],
        [IntegrationJobStatus.DeadLettered] = [IntegrationJobStatus.Pending]
    };

    public static bool CanTransition(IntegrationJobStatus from, IntegrationJobStatus to) => Allowed[from].Contains(to);
    public static void Transition(IntegrationJob job, IntegrationJobStatus next, DateTime now)
    {
        if (!CanTransition(job.Status, next)) throw new InvalidOperationException($"Invalid integration job transition: {job.Status} -> {next}.");
        job.Status = next;
        job.UpdatedAt = now;
        if (next is IntegrationJobStatus.Succeeded or IntegrationJobStatus.DeadLettered) job.CompletedAt = now;
        else if (next is IntegrationJobStatus.Pending or IntegrationJobStatus.Processing or IntegrationJobStatus.RetryScheduled) job.CompletedAt = null;
    }
}
