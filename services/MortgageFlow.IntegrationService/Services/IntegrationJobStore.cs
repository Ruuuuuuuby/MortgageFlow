using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using MortgageFlow.IntegrationService.Data;
using MortgageFlow.IntegrationService.Domain;

namespace MortgageFlow.IntegrationService.Services;

public sealed class IntegrationJobStore(IntegrationDbContext db, RetryPolicy retryPolicy, IOptions<IntegrationWorkerOptions> options)
{
    private readonly IntegrationWorkerOptions _options = options.Value;

    public async Task<(IntegrationJob Job, bool Created)> CreateOrGetAsync(int loanId, string loanNumber, string callerIdempotencyKey, string correlationId, CancellationToken ct, long? aggregateVersion = null)
    {
        var key = IdempotencyKeyGenerator.Create(loanId, callerIdempotencyKey);
        var existing = await db.IntegrationJobs.AsNoTracking().SingleOrDefaultAsync(x => x.IdempotencyKey == key, ct);
        if (existing is not null) return (existing, false);
        var now = DateTime.UtcNow;
        var job = new IntegrationJob { LoanId = loanId, LoanNumber = loanNumber, OperationType = "LoanSync", Status = IntegrationJobStatus.Pending, IdempotencyKey = key, MaxAttempts = _options.MaxAttempts, CreatedAt = now, UpdatedAt = now, CorrelationId = correlationId, AggregateVersion = aggregateVersion };
        db.IntegrationJobs.Add(job);
        try { await db.SaveChangesAsync(ct); return (job, true); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var winner = await db.IntegrationJobs.AsNoTracking().SingleOrDefaultAsync(x => x.IdempotencyKey == key, ct);
            if (winner is not null) return (winner, false);
            throw;
        }
    }

    public async Task<IntegrationJob?> ClaimNextAsync(CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        var claimToken = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var leaseUntil = now.AddSeconds(Math.Clamp(_options.LeaseTimeoutSeconds, 30, 3600));
        command.CommandText = """
            ;WITH next_job AS (
                SELECT TOP (1) candidate.*
                FROM dbo.IntegrationJobs AS candidate WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE candidate.[AttemptCount] < candidate.[MaxAttempts]
                  AND (candidate.[Status] = N'Pending' OR (candidate.[Status] = N'RetryScheduled' AND (candidate.[NextRetryAt] IS NULL OR candidate.[NextRetryAt] <= @now)))
                  AND (candidate.[AggregateVersion] IS NULL OR NOT EXISTS (
                      SELECT 1 FROM dbo.IntegrationJobs AS earlier
                      WHERE earlier.[LoanId] = candidate.[LoanId]
                        AND earlier.[AggregateVersion] IS NOT NULL
                        AND earlier.[AggregateVersion] < candidate.[AggregateVersion]
                        AND earlier.[Status] IN (N'Pending', N'Processing', N'RetryScheduled')
                  ))
                ORDER BY candidate.[CreatedAt], candidate.[Id]
            )
            UPDATE next_job
            SET [Status] = N'Processing', [AttemptCount] = [AttemptCount] + 1, [UpdatedAt] = @now, [NextRetryAt] = NULL,
                [ClaimToken] = @claimToken, [LeaseExpiresAt] = @leaseUntil
            OUTPUT INSERTED.[Id];
            """;
        AddParameter(command, "@now", DbType.DateTime2, now);
        AddParameter(command, "@claimToken", DbType.Guid, claimToken);
        AddParameter(command, "@leaseUntil", DbType.DateTime2, leaseUntil);
        var result = await command.ExecuteScalarAsync(ct);
        if (result is null or DBNull) { await transaction.CommitAsync(ct); return null; }
        var id = Convert.ToInt64(result);
        var job = await db.IntegrationJobs.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        await transaction.CommitAsync(ct);
        return job;
    }

    public async Task StartAttemptAsync(IntegrationJob job, CancellationToken ct)
    {
        db.IntegrationAttempts.Add(new IntegrationAttempt { IntegrationJobId = job.Id, AttemptNumber = job.AttemptCount, StartedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
    }

    public async Task CompleteAsync(IntegrationJob job, int? statusCode, CancellationToken ct)
    {
        var tracked = await db.IntegrationJobs.SingleOrDefaultAsync(x => x.Id == job.Id && x.Status == IntegrationJobStatus.Processing && x.ClaimToken == job.ClaimToken && x.ClaimToken != null, ct);
        if (tracked is null) return;
        var attempt = await db.IntegrationAttempts.SingleAsync(x => x.IntegrationJobId == job.Id && x.AttemptNumber == job.AttemptCount, ct);
        var now = DateTime.UtcNow;
        JobStateTransitions.Apply(tracked, IntegrationJobStatus.Succeeded, now);
        tracked.LoanNumber = job.LoanNumber;
        tracked.LastError = null;
        tracked.ClaimToken = null; tracked.LeaseExpiresAt = null;
        attempt.CompletedAt = now; attempt.HttpStatusCode = statusCode; attempt.Result = "Succeeded";
        await db.SaveChangesAsync(ct);
    }

    public async Task FailAsync(IntegrationJob job, int? statusCode, string sanitizedReason, TimeSpan? retryAfter, bool networkFailure, CancellationToken ct)
    {
        var tracked = await db.IntegrationJobs.SingleOrDefaultAsync(x => x.Id == job.Id && x.Status == IntegrationJobStatus.Processing && x.ClaimToken == job.ClaimToken && x.ClaimToken != null, ct);
        if (tracked is null) return;
        var attempt = await db.IntegrationAttempts.SingleAsync(x => x.IntegrationJobId == job.Id && x.AttemptNumber == job.AttemptCount, ct);
        var retry = retryPolicy.HasAttemptsRemaining(tracked.AttemptCount, tracked.MaxAttempts, statusCode, networkFailure);
        var next = retry ? IntegrationJobStatus.RetryScheduled : IntegrationJobStatus.DeadLettered;
        var now = DateTime.UtcNow;
        JobStateTransitions.Apply(tracked, next, now);
        tracked.LoanNumber = job.LoanNumber;
        tracked.LastError = Sanitize(sanitizedReason);
        tracked.ClaimToken = null; tracked.LeaseExpiresAt = null;
        tracked.NextRetryAt = retry ? now + retryPolicy.GetDelay(tracked.AttemptCount, retryAfter) : null;
        attempt.CompletedAt = now; attempt.HttpStatusCode = statusCode; attempt.Result = next.ToString(); attempt.SanitizedErrorMessage = tracked.LastError;
        await db.SaveChangesAsync(ct);
    }

    private static void AddParameter(System.Data.Common.DbCommand command, string name, DbType type, object value)
    {
        var parameter = command.CreateParameter(); parameter.ParameterName = name; parameter.DbType = type; parameter.Value = value; command.Parameters.Add(parameter);
    }

    public async Task<ExternalLoanMapping?> FindMappingAsync(int loanId, CancellationToken ct) => await db.ExternalLoanMappings.AsNoTracking().SingleOrDefaultAsync(x => x.InternalLoanId == loanId, ct);

    public async Task SaveMappingAsync(int loanId, string externalId, long version, CancellationToken ct)
    {
        var mapping = await db.ExternalLoanMappings.SingleOrDefaultAsync(x => x.InternalLoanId == loanId, ct);
        if (mapping is null) db.ExternalLoanMappings.Add(new ExternalLoanMapping { InternalLoanId = loanId, ExternalLoanId = externalId, LastSyncedVersion = version, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        else { mapping.ExternalLoanId = externalId; mapping.LastSyncedVersion = Math.Max(mapping.LastSyncedVersion ?? 0, version); mapping.UpdatedAt = DateTime.UtcNow; }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var concurrent = await db.ExternalLoanMappings.AsNoTracking().SingleOrDefaultAsync(x => x.InternalLoanId == loanId, ct);
            if (concurrent?.ExternalLoanId == externalId) return;
            throw;
        }
    }

    public async Task<bool> RetryManuallyAsync(long id, CancellationToken ct)
    {
        var job = await db.IntegrationJobs.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (job is null || job.Status != IntegrationJobStatus.DeadLettered) return false;
        JobStateTransitions.Apply(job, IntegrationJobStatus.Pending, DateTime.UtcNow);
        job.MaxAttempts = checked(job.AttemptCount + _options.MaxAttempts);
        job.NextRetryAt = null; job.CompletedAt = null; job.LastError = null;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task RecoverAbandonedAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var cutoff = now.AddSeconds(-Math.Max(30, _options.LeaseTimeoutSeconds));
        var ids = await db.IntegrationJobs.AsNoTracking().Where(x => x.Status == IntegrationJobStatus.Processing && (x.LeaseExpiresAt <= now || x.LeaseExpiresAt == null && x.UpdatedAt < cutoff)).OrderBy(x => x.LeaseExpiresAt ?? x.UpdatedAt).Select(x => x.Id).Take(50).ToListAsync(ct);
        foreach (var id in ids)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var job = await db.IntegrationJobs.SingleOrDefaultAsync(x => x.Id == id && x.Status == IntegrationJobStatus.Processing && (x.LeaseExpiresAt <= now || x.LeaseExpiresAt == null && x.UpdatedAt < cutoff), ct);
            if (job is null) { await transaction.CommitAsync(ct); continue; }
            var attempt = await db.IntegrationAttempts.SingleOrDefaultAsync(x => x.IntegrationJobId == id && x.AttemptNumber == job.AttemptCount && x.CompletedAt == null, ct);
            var recoveredAt = DateTime.UtcNow;
            var retry = job.AttemptCount < job.MaxAttempts;
            JobStateTransitions.Apply(job, retry ? IntegrationJobStatus.RetryScheduled : IntegrationJobStatus.DeadLettered, recoveredAt);
            job.LastError = "Processing lease expired; outcome is unknown.";
            job.NextRetryAt = retry ? recoveredAt + retryPolicy.GetDelay(job.AttemptCount) : null;
            job.ClaimToken = null; job.LeaseExpiresAt = null;
            if (attempt is not null) { attempt.CompletedAt = recoveredAt; attempt.Result = job.Status.ToString(); attempt.SanitizedErrorMessage = job.LastError; }
            try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
            catch (DbUpdateConcurrencyException) { await transaction.RollbackAsync(ct); db.ChangeTracker.Clear(); }
        }
    }

    public static string Sanitize(string reason)
    {
        var clean = new string(reason.Where(c => !char.IsControl(c)).ToArray());
        return clean.Length <= 500 ? clean : clean[..500];
    }
}
