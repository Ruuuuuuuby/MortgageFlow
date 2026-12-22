using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MortgageFlow.LoanService.Contracts;
using MortgageFlow.LoanService.Data;
using MortgageFlow.LoanService.Domain;
using MortgageFlow.LoanService.Services;

namespace MortgageFlow.LoanService.Controllers;

/// <summary>Local demonstration management API. Production access requires authorization.</summary>
[ApiController]
[Route("api/outbox")]
public sealed class OutboxController(LoanDbContext db, OutboxStore store) : ControllerBase
{
    [HttpGet("messages")]
    public async Task<ActionResult<OutboxMessageListResponse>> List([FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100) { ModelState.AddModelError("pagination", "Page must be positive and pageSize must be between 1 and 100."); return ValidationProblem(ModelState); }
        OutboxStatus? filter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<OutboxStatus>(status, true, out var parsed) || !Enum.IsDefined(parsed)) { ModelState.AddModelError("status", "Unknown outbox status."); return ValidationProblem(ModelState); }
            filter = parsed;
        }
        IQueryable<OutboxMessage> query = db.OutboxMessages.AsNoTracking();
        if (filter.HasValue) query = query.Where(x => x.Status == filter.Value);
        var count = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return Ok(new OutboxMessageListResponse(items.Select(ToResponse).ToArray(), page, pageSize, count));
    }

    [HttpGet("messages/{id:long}")]
    public async Task<ActionResult<OutboxMessageResponse>> Get(long id, CancellationToken ct)
    {
        var message = await db.OutboxMessages.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        return message is null ? NotFound() : Ok(ToResponse(message));
    }

    [HttpGet("statistics")]
    public async Task<ActionResult<OutboxStatisticsResponse>> Statistics(CancellationToken ct)
    {
        var groups = await db.OutboxMessages.AsNoTracking().GroupBy(x => x.Status).Select(x => new { Status = x.Key, Count = x.Count() }).ToListAsync(ct);
        int Count(OutboxStatus status) => groups.Where(x => x.Status == status).Sum(x => x.Count);
        return Ok(new OutboxStatisticsResponse(Count(OutboxStatus.Pending), Count(OutboxStatus.Processing), Count(OutboxStatus.RetryScheduled), Count(OutboxStatus.Published), Count(OutboxStatus.DeadLettered), groups.Sum(x => x.Count)));
    }

    [HttpPost("messages/{id:long}/retry")]
    public async Task<IActionResult> Retry(long id, CancellationToken ct)
    {
        try
        {
            if (!await store.RetryManuallyAsync(id, ct))
            {
                var exists = await db.OutboxMessages.AnyAsync(x => x.Id == id, ct);
                return exists ? Conflict(new ProblemDetails { Status = 409, Title = "Outbox message is not eligible for retry", Detail = "Only dead-lettered messages can be manually retried." }) : NotFound();
            }
            var message = await db.OutboxMessages.AsNoTracking().SingleAsync(x => x.Id == id, ct);
            return AcceptedAtAction(nameof(Get), new { id }, ToResponse(message));
        }
        catch (DbUpdateConcurrencyException) { return Conflict(new ProblemDetails { Status = 409, Title = "Outbox message changed", Detail = "The message changed while retry was requested." }); }
    }

    private static OutboxMessageResponse ToResponse(OutboxMessage x) => new(x.Id, x.EventId, x.EventType, x.AggregateId, x.AggregateVersion, x.Status, x.AttemptCount, x.MaxAttempts, x.NextRetryAt, x.CreatedAt, x.UpdatedAt, x.ProcessedAt, x.LastError, x.CorrelationId, x.LeaseOwner, x.LeaseExpiresAt);
}
