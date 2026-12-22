using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using MortgageFlow.LoanService.Data;
using MortgageFlow.LoanService.Domain;

namespace MortgageFlow.LoanService.Services;

public sealed class OutboxDispatcherOptions
{
    public int PollIntervalSeconds { get; set; } = 2;
    public int LeaseTimeoutSeconds { get; set; } = 120;
    public int MaxAttempts { get; set; } = 5;
    public int BaseRetryDelaySeconds { get; set; } = 2;
    public int MaxRetryDelaySeconds { get; set; } = 300;
    public int HttpTimeoutSeconds { get; set; } = 10;
}

public sealed class OutboxDeliveryException : Exception
{
    public OutboxDeliveryException(string message, int? statusCode = null, TimeSpan? retryAfter = null, Exception? innerException = null) : base(message, innerException)
    { StatusCode = statusCode; RetryAfter = retryAfter; }
    public int? StatusCode { get; }
    public TimeSpan? RetryAfter { get; }
    public bool IsTransient => OutboxRetryPolicy.IsTransient(StatusCode, InnerException);
}

public sealed class OutboxRetryPolicy(IOptions<OutboxDispatcherOptions> options)
{
    private readonly OutboxDispatcherOptions _options = options.Value;
    public static bool IsTransient(int? statusCode, Exception? exception = null) => exception is HttpRequestException or TimeoutException or TaskCanceledException || statusCode is 408 or 429 || statusCode is >= 500 and <= 599;
    public bool HasAttemptsRemaining(int count, int max, int? statusCode, Exception? exception = null) => count < max && IsTransient(statusCode, exception);
    public TimeSpan Delay(int count, TimeSpan? retryAfter = null)
    {
        var seconds = Math.Min(_options.MaxRetryDelaySeconds, _options.BaseRetryDelaySeconds * Math.Pow(2, Math.Clamp(count - 1, 0, 30)));
        if (retryAfter.HasValue) seconds = Math.Clamp(retryAfter.Value.TotalSeconds, 1, _options.MaxRetryDelaySeconds);
        return TimeSpan.FromSeconds(seconds);
    }
}

public interface IIntegrationEventClient
{
    Task<int> DeliverAsync(OutboxMessage message, CancellationToken cancellationToken);
}

public sealed class IntegrationEventClient(HttpClient client) : IIntegrationEventClient
{
    public async Task<int> DeliverAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/integrations/loans/{message.AggregateId}/sync");
        request.Headers.TryAddWithoutValidation("Idempotency-Key", message.EventId.ToString("D"));
        request.Headers.TryAddWithoutValidation("X-Correlation-ID", message.CorrelationId);
        request.Headers.TryAddWithoutValidation("X-Aggregate-Version", message.AggregateVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.Accepted || response.IsSuccessStatusCode) return (int)response.StatusCode;
            var delay = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
            throw new OutboxDeliveryException($"Integration Service returned HTTP {(int)response.StatusCode}.", (int)response.StatusCode, delay);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (TaskCanceledException ex) { throw new OutboxDeliveryException("Integration Service request timed out.", innerException: ex); }
        catch (HttpRequestException ex) { throw new OutboxDeliveryException("Integration Service is unavailable.", innerException: ex); }
    }
}

public sealed class OutboxStore(LoanDbContext db, OutboxRetryPolicy retryPolicy, IOptions<OutboxDispatcherOptions> options)
{
    private readonly OutboxDispatcherOptions _options = options.Value;

    public async Task<OutboxMessage?> ClaimNextAsync(string leaseOwner, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var token = Guid.NewGuid(); var now = DateTime.UtcNow; var expires = now.AddSeconds(Math.Clamp(_options.LeaseTimeoutSeconds, 30, 3600));
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = """
            ;WITH next_message AS (
                SELECT TOP (1) * FROM dbo.OutboxMessages WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE [AttemptCount] < [MaxAttempts]
                  AND ([Status] = N'Pending' OR ([Status] = N'RetryScheduled' AND ([NextRetryAt] IS NULL OR [NextRetryAt] <= @now)))
                ORDER BY [CreatedAt], [Id]
            )
            UPDATE next_message
            SET [Status] = N'Processing', [AttemptCount] = [AttemptCount] + 1, [UpdatedAt] = @now,
                [NextRetryAt] = NULL, [ClaimToken] = @token, [LeaseOwner] = @owner, [LeaseExpiresAt] = @expires
            OUTPUT INSERTED.[Id];
            """;
        AddParameter(command, "@now", DbType.DateTime2, now); AddParameter(command, "@token", DbType.Guid, token); AddParameter(command, "@owner", DbType.String, leaseOwner); AddParameter(command, "@expires", DbType.DateTime2, expires);
        var value = await command.ExecuteScalarAsync(ct);
        if (value is null or DBNull) { await transaction.CommitAsync(ct); return null; }
        var id = Convert.ToInt64(value);
        var claimed = await db.OutboxMessages.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        await transaction.CommitAsync(ct);
        return claimed;
    }

    public async Task<bool> MarkPublishedAsync(long id, Guid claimToken, int statusCode, CancellationToken ct)
    {
        var row = await db.OutboxMessages.SingleOrDefaultAsync(x => x.Id == id && x.Status == OutboxStatus.Processing && x.ClaimToken == claimToken, ct);
        if (row is null) return false;
        OutboxStateMachine.Transition(row, OutboxStatus.Published, DateTime.UtcNow);
        row.LastError = null; row.NextRetryAt = null; ClearLease(row);
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return false; }
    }

    public async Task<bool> MarkFailedAsync(OutboxMessage claimed, int? statusCode, string sanitizedReason, TimeSpan? retryAfter, Exception? cause, CancellationToken ct)
    {
        var row = await db.OutboxMessages.SingleOrDefaultAsync(x => x.Id == claimed.Id && x.Status == OutboxStatus.Processing && x.ClaimToken == claimed.ClaimToken, ct);
        if (row is null) return false;
        var retry = retryPolicy.HasAttemptsRemaining(row.AttemptCount, row.MaxAttempts, statusCode, cause);
        var next = retry ? OutboxStatus.RetryScheduled : OutboxStatus.DeadLettered;
        var now = DateTime.UtcNow;
        OutboxStateMachine.Transition(row, next, now);
        row.LastError = Sanitize(sanitizedReason); row.NextRetryAt = retry ? now + retryPolicy.Delay(row.AttemptCount, retryAfter) : null;
        ClearLease(row);
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return false; }
    }

    public async Task RecoverExpiredLeasesAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var expired = await db.OutboxMessages.AsNoTracking().Where(x => x.Status == OutboxStatus.Processing && x.LeaseExpiresAt <= now).OrderBy(x => x.LeaseExpiresAt).Select(x => x.Id).Take(100).ToListAsync(ct);
        foreach (var id in expired)
        {
            var row = await db.OutboxMessages.SingleOrDefaultAsync(x => x.Id == id && x.Status == OutboxStatus.Processing && x.LeaseExpiresAt <= now, ct);
            if (row is null) continue;
            var retry = row.AttemptCount < row.MaxAttempts;
            OutboxStateMachine.Transition(row, retry ? OutboxStatus.RetryScheduled : OutboxStatus.DeadLettered, now);
            row.NextRetryAt = retry ? now + retryPolicy.Delay(row.AttemptCount) : null;
            row.LastError = "Outbox processing lease expired; delivery outcome is unknown.";
            ClearLease(row);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); }
        }
    }

    public async Task<bool> RetryManuallyAsync(long id, CancellationToken ct)
    {
        var row = await db.OutboxMessages.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null || row.Status != OutboxStatus.DeadLettered) return false;
        OutboxStateMachine.Transition(row, OutboxStatus.Pending, DateTime.UtcNow);
        row.MaxAttempts = checked(row.AttemptCount + _options.MaxAttempts);
        row.NextRetryAt = null; row.LastError = null; ClearLease(row);
        await db.SaveChangesAsync(ct); return true;
    }

    private static void AddParameter(System.Data.Common.DbCommand command, string name, DbType type, object value)
    {
        var parameter = command.CreateParameter(); parameter.ParameterName = name; parameter.DbType = type; parameter.Value = value; command.Parameters.Add(parameter);
    }
    private static void ClearLease(OutboxMessage row) { row.ClaimToken = null; row.LeaseOwner = null; row.LeaseExpiresAt = null; }
    public static string Sanitize(string reason) { var clean = new string(reason.Where(c => !char.IsControl(c)).ToArray()); return clean.Length <= 500 ? clean : clean[..500]; }
}

public sealed class OutboxDispatchProcessor(OutboxStore store, IIntegrationEventClient integration, ILogger<OutboxDispatchProcessor> logger)
{
    public async Task<bool> ProcessOneAsync(string workerId, CancellationToken ct)
    {
        await store.RecoverExpiredLeasesAsync(ct);
        var message = await store.ClaimNextAsync(workerId, ct);
        if (message is null) return false;
        try
        {
            var status = await integration.DeliverAsync(message, ct);
            var published = await store.MarkPublishedAsync(message.Id, message.ClaimToken!.Value, status, ct);
            if (published) logger.LogInformation("Published outbox event {EventId} ({EventType}) for loan {LoanId} at version {Version}", message.EventId, message.EventType, message.AggregateId, message.AggregateVersion);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OutboxDeliveryException ex)
        {
            var reason = ex.StatusCode.HasValue ? $"Integration Service returned HTTP {ex.StatusCode.Value}." : ex.Message;
            await store.MarkFailedAsync(message, ex.StatusCode, reason, ex.RetryAfter, ex.InnerException, ct);
            logger.LogWarning("Outbox event {EventId} delivery failed with status {StatusCode}; transient={Transient}", message.EventId, ex.StatusCode, ex.IsTransient);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected outbox dispatch failure for event {EventId}", message.EventId);
            await store.MarkFailedAsync(message, null, "Unexpected dispatch failure.", null, ex, ct);
            return true;
        }
    }
}

public sealed class OutboxDispatcher(IServiceScopeFactory scopeFactory, IOptions<OutboxDispatcherOptions> options, ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private readonly string _workerId = $"{Environment.MachineName}:{Guid.NewGuid():N}";
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Clamp(options.Value.PollIntervalSeconds, 1, 60)));
        logger.LogInformation("Outbox dispatcher {WorkerId} started", _workerId);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                bool processed;
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    processed = await scope.ServiceProvider.GetRequiredService<OutboxDispatchProcessor>().ProcessOneAsync(_workerId, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex) { logger.LogError(ex, "Outbox polling iteration failed"); processed = false; }
                if (!processed && !await timer.WaitForNextTickAsync(stoppingToken)) break;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        logger.LogInformation("Outbox dispatcher {WorkerId} stopped", _workerId);
    }
}
