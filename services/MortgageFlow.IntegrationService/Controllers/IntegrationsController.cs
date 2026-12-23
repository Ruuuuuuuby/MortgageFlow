using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MortgageFlow.IntegrationService.Contracts;
using MortgageFlow.IntegrationService.Data;
using MortgageFlow.IntegrationService.Domain;
using MortgageFlow.IntegrationService.Services;

namespace MortgageFlow.IntegrationService.Controllers;

[ApiController]
[Route("api/integrations")]
public sealed class IntegrationsController(IntegrationDbContext db, IntegrationJobStore store) : ControllerBase
{
    [HttpPost("loans/{loanId:int}/sync")]
    public async Task<IActionResult> Synchronize(int loanId, CancellationToken ct)
    {
        if (loanId <= 0) { ModelState.AddModelError("loanId", "Loan id must be positive."); return ValidationProblem(ModelState); }
        if (!Request.Headers.TryGetValue("Idempotency-Key", out var rawKey) || string.IsNullOrWhiteSpace(rawKey))
        {
            ModelState.AddModelError("Idempotency-Key", "A caller-generated Idempotency-Key header is required."); return ValidationProblem(ModelState);
        }
        if (rawKey.ToString().Length > 200) { ModelState.AddModelError("Idempotency-Key", "Idempotency-Key cannot exceed 200 characters."); return ValidationProblem(ModelState); }
        var correlation = Request.Headers.TryGetValue("X-Correlation-ID", out var correlationHeader) && Guid.TryParse(correlationHeader.ToString(), out var suppliedCorrelation)
            ? suppliedCorrelation.ToString("D") : Guid.NewGuid().ToString("D");
        long? aggregateVersion = null;
        if (Request.Headers.TryGetValue("X-Aggregate-Version", out var rawVersion))
        {
            if (!long.TryParse(rawVersion, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsedVersion) || parsedVersion <= 0)
            { ModelState.AddModelError("X-Aggregate-Version", "Aggregate version must be a positive SQL rowversion integer."); return ValidationProblem(ModelState); }
            aggregateVersion = parsedVersion;
        }
        var result = await store.CreateOrGetAsync(loanId, $"Loan {loanId}", rawKey.ToString(), correlation, ct, aggregateVersion);
        return AcceptedAtAction(nameof(GetJob), new { id = result.Job.Id }, ToResponse(result.Job));
    }

    [HttpGet("jobs")]
    public async Task<ActionResult<IntegrationJobListResponse>> ListJobs([FromQuery] string? status, [FromQuery] int? loanId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100) { ModelState.AddModelError("pagination", "Page must be positive and pageSize must be between 1 and 100."); return ValidationProblem(ModelState); }
        if (loanId is <= 0) { ModelState.AddModelError("loanId", "LoanId must be positive."); return ValidationProblem(ModelState); }
        IntegrationJobStatus? filter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<IntegrationJobStatus>(status, true, out var parsed) || !Enum.IsDefined(parsed)) { ModelState.AddModelError("status", "Unknown job status."); return ValidationProblem(ModelState); }
            filter = parsed;
        }
        IQueryable<IntegrationJob> query = db.IntegrationJobs.AsNoTracking();
        if (filter.HasValue) query = query.Where(x => x.Status == filter.Value);
        if (loanId.HasValue) query = query.Where(x => x.LoanId == loanId.Value);
        var count = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return Ok(new IntegrationJobListResponse(items.Select(ToResponse).ToArray(), page, pageSize, count));
    }

    [HttpGet("jobs/{id:long}")]
    public async Task<ActionResult<IntegrationJobResponse>> GetJob(long id, CancellationToken ct)
    {
        var job = await db.IntegrationJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        return job is null ? NotFound() : Ok(ToResponse(job));
    }

    [HttpGet("jobs/{id:long}/attempts")]
    public async Task<ActionResult<IReadOnlyList<IntegrationAttemptResponse>>> Attempts(long id, CancellationToken ct)
    {
        if (!await db.IntegrationJobs.AnyAsync(x => x.Id == id, ct)) return NotFound();
        var attempts = await db.IntegrationAttempts.AsNoTracking().Where(x => x.IntegrationJobId == id).OrderBy(x => x.AttemptNumber).Select(x => new IntegrationAttemptResponse(x.Id, x.IntegrationJobId, x.AttemptNumber, x.StartedAt, x.CompletedAt, x.HttpStatusCode, x.Result, x.SanitizedErrorMessage)).ToListAsync(ct);
        return Ok(attempts);
    }

    [HttpPost("jobs/{id:long}/retry")]
    public async Task<IActionResult> Retry(long id, CancellationToken ct)
    {
        try
        {
            if (!await store.RetryManuallyAsync(id, ct)) return await NotFoundOrConflictAsync(id, ct);
            var job = await db.IntegrationJobs.AsNoTracking().SingleAsync(x => x.Id == id, ct);
            return AcceptedAtAction(nameof(GetJob), new { id }, ToResponse(job));
        }
        catch (DbUpdateConcurrencyException) { return Conflict(new ProblemDetails { Status = 409, Title = "Job changed", Detail = "The job changed while retry was requested." }); }
    }

    [HttpGet("mappings/{loanId:int}")]
    public async Task<ActionResult<ExternalLoanMappingResponse>> Mapping(int loanId, CancellationToken ct)
    {
        var mapping = await db.ExternalLoanMappings.AsNoTracking().SingleOrDefaultAsync(x => x.InternalLoanId == loanId, ct);
        return mapping is null ? NotFound() : Ok(new ExternalLoanMappingResponse(mapping.InternalLoanId, mapping.ExternalLoanId, mapping.LastSyncedVersion, mapping.CreatedAt, mapping.UpdatedAt));
    }

    [HttpGet("statistics")]
    public async Task<ActionResult<IntegrationStatisticsResponse>> Statistics(CancellationToken ct)
    {
        var groups = await db.IntegrationJobs.AsNoTracking().GroupBy(x => x.Status).Select(x => new { Status = x.Key, Count = x.Count() }).ToListAsync(ct);
        int Count(IntegrationJobStatus status) => groups.Where(x => x.Status == status).Sum(x => x.Count);
        return Ok(new IntegrationStatisticsResponse(Count(IntegrationJobStatus.Pending), Count(IntegrationJobStatus.Processing), Count(IntegrationJobStatus.RetryScheduled), Count(IntegrationJobStatus.Succeeded), Count(IntegrationJobStatus.DeadLettered), groups.Sum(x => x.Count)));
    }

    private async Task<IActionResult> NotFoundOrConflictAsync(long id, CancellationToken ct)
    {
        var exists = await db.IntegrationJobs.AnyAsync(x => x.Id == id, ct);
        return exists ? Conflict(new ProblemDetails { Status = 409, Title = "Job is not eligible for retry", Detail = "Only dead-lettered jobs can be manually retried." }) : NotFound();
    }

    internal static IntegrationJobResponse ToResponse(IntegrationJob x) => new(x.Id, x.LoanId, x.LoanNumber, x.OperationType, x.Status, x.AttemptCount, x.MaxAttempts, x.NextRetryAt, x.LastError, x.CreatedAt, x.UpdatedAt, x.CompletedAt, x.CorrelationId, x.AggregateVersion);
}
