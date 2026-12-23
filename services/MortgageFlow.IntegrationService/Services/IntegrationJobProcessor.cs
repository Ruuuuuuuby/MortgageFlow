using MortgageFlow.IntegrationService.Clients;
using MortgageFlow.IntegrationService.Contracts;
using MortgageFlow.IntegrationService.Domain;
using Microsoft.Extensions.Options;
using System.Buffers.Binary;

namespace MortgageFlow.IntegrationService.Services;

public sealed class IntegrationJobProcessor(IntegrationJobStore store, ILoanServiceClient loanService, IEncompassClient encompass, ILogger<IntegrationJobProcessor> logger)
{
    public async Task<bool> ProcessOneAsync(CancellationToken cancellationToken)
    {
        await store.RecoverAbandonedAsync(cancellationToken);
        var job = await store.ClaimNextAsync(cancellationToken);
        if (job is null) return false;
        await store.StartAttemptAsync(job, cancellationToken);
        logger.LogInformation("Processing integration job {JobId} for loan {LoanId}; attempt {AttemptNumber}; correlation {CorrelationId}", job.Id, job.LoanId, job.AttemptCount, job.CorrelationId);
        try
        {
            var loan = await loanService.GetLoanAsync(job.LoanId, job.CorrelationId, cancellationToken);
            job.LoanNumber = loan.LoanNumber;
            var version = GetAggregateVersion(loan.RowVersion);
            if (job.AggregateVersion is { } eventVersion && version < eventVersion)
                throw new IntegrationFailureException("Loan Service snapshot is behind the outbox event version.", 503);
            var mapping = await store.FindMappingAsync(job.LoanId, cancellationToken);
            if (mapping?.LastSyncedVersion is { } syncedVersion && syncedVersion >= version)
            {
                await store.CompleteAsync(job, 200, cancellationToken);
                logger.LogInformation("Integration job {JobId} was already superseded by aggregate version {AggregateVersion}", job.Id, syncedVersion);
                return true;
            }
            var externalRequest = MapLoan(loan, version);
            ExternalLoanResponse external;
            if (mapping is null)
            {
                // Stable across every retry and later sync request for this internal loan. The mock returns the original result on a duplicate key.
                external = await encompass.CreateLoanAsync(externalRequest, $"mortgageflow-loan-{job.LoanId}", job.CorrelationId, cancellationToken);
                await store.SaveMappingAsync(job.LoanId, external.ExternalLoanId, version, cancellationToken);
            }
            else
            {
                try
                {
                    await encompass.GetLoanAsync(mapping.ExternalLoanId, job.CorrelationId, cancellationToken);
                    external = await encompass.UpdateLoanAsync(mapping.ExternalLoanId, externalRequest, job.CorrelationId, cancellationToken);
                }
                catch (IntegrationFailureException ex) when (ex.StatusCode == 404)
                {
                    // Safe repair for mappings whose prior in-memory mock record vanished. Keep the stable create key and replace only this loan's mapping.
                    external = await encompass.CreateLoanAsync(externalRequest, $"mortgageflow-loan-{job.LoanId}", job.CorrelationId, cancellationToken);
                }
                await store.SaveMappingAsync(job.LoanId, external.ExternalLoanId, version, cancellationToken);
            }
            await store.CompleteAsync(job, external.ResponseStatusCode, cancellationToken);
            logger.LogInformation("Integration job {JobId} succeeded with external mapping established", job.Id);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Leave Processing and the open attempt for lease-based recovery after shutdown or process loss.
            throw;
        }
        catch (IntegrationFailureException ex)
        {
            var reason = ex.StatusCode.HasValue ? $"Downstream HTTP {ex.StatusCode.Value}." : ex.Message;
            await store.FailAsync(job, ex.StatusCode, reason, ex.RetryAfter, ex.IsTransient && ex.StatusCode is null, cancellationToken);
            logger.LogWarning("Integration job {JobId} failed with status {StatusCode}; transient={Transient}", job.Id, ex.StatusCode, ex.IsTransient);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Integration job {JobId} failed unexpectedly", job.Id);
            await store.FailAsync(job, null, "Unexpected processing failure.", null, true, cancellationToken);
        }
        return true;
    }

    public static ExternalLoanRequest MapLoan(LoanServiceLoan loan, long? aggregateVersion = null) => new(loan.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), loan.LoanNumber, loan.BorrowerName, loan.BorrowerEmail, loan.Principal, loan.InterestRate, loan.TermMonths, loan.PropertyAddress, loan.Status, aggregateVersion ?? GetAggregateVersion(loan.RowVersion));

    public static long GetAggregateVersion(string rowVersion)
    {
        var bytes = Convert.FromBase64String(rowVersion);
        if (bytes.Length != 8) throw new IntegrationFailureException("Loan Service returned an invalid RowVersion.", 502);
        return unchecked((long)BinaryPrimitives.ReadUInt64BigEndian(bytes));
    }
}

public sealed class IntegrationWorker(IServiceScopeFactory scopeFactory, IOptions<IntegrationWorkerOptions> options, ILogger<IntegrationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(options.Value.PollIntervalSeconds, 1, 60));
        using var timer = new PeriodicTimer(interval);
        logger.LogInformation("Integration worker started; poll interval {Interval}; abandoned processing lease {LeaseSeconds}s", interval, options.Value.LeaseTimeoutSeconds);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                bool processed;
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    processed = await scope.ServiceProvider.GetRequiredService<IntegrationJobProcessor>().ProcessOneAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Integration worker polling iteration failed");
                    processed = false;
                }
                if (!processed && !await timer.WaitForNextTickAsync(stoppingToken)) break;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        logger.LogInformation("Integration worker stopped");
    }
}
