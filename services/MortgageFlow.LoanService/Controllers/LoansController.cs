using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MortgageFlow.LoanService.Contracts;
using MortgageFlow.LoanService.Services;

namespace MortgageFlow.LoanService.Controllers;

[ApiController]
[Route("api/loans")]
public sealed class LoansController(ILoanService loans, ILoanValidationClient validationClient) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<LoanResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<LoanResponse>> Create(CreateLoanRequest request, CancellationToken ct)
    {
        var result = await loans.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
    }

    [HttpGet]
    public async Task<ActionResult<LoanListResponse>> List([FromQuery] string? search, [FromQuery] int? statusId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100) { ModelState.AddModelError("pagination", "Page must be at least 1 and pageSize must be between 1 and 100."); return ValidationProblem(ModelState); }
        if (statusId is < 1 or > 4) { ModelState.AddModelError("statusId", "StatusId must be between 1 and 4."); return ValidationProblem(ModelState); }
        return Ok(await loans.ListAsync(search, statusId, page, pageSize, ct));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<LoanResponse>> GetById(int id, CancellationToken ct) => await loans.GetAsync(id, ct) is { } loan ? Ok(loan) : NotFound();

    [HttpPut("{id:int}")]
    public async Task<ActionResult<LoanResponse>> Update(int id, UpdateLoanRequest request, CancellationToken ct)
    {
        try { var result = await loans.UpdateAsync(id, request, ct); return result is null ? NotFound() : Ok(result); }
        catch (DbUpdateConcurrencyException) { return Conflict(new ProblemDetails { Status = StatusCodes.Status409Conflict, Title = "Concurrency conflict", Detail = "The loan changed since it was read. Reload it and retry with its current RowVersion." }); }
        catch (ArgumentException ex) { ModelState.AddModelError("rowVersion", ex.Message); return ValidationProblem(ModelState); }
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct) => await loans.DeleteAsync(id, ct) ? NoContent() : NotFound();

    [HttpGet("{id:int}/audit")]
    public async Task<ActionResult<IReadOnlyList<AuditLogResponse>>> Audit(int id, CancellationToken ct) => await loans.GetAuditAsync(id, ct) is { } audit ? Ok(audit) : NotFound();

    [HttpGet("statistics")]
    public async Task<ActionResult<LoanStatisticsResponse>> Statistics(CancellationToken ct) => Ok(await loans.GetStatisticsAsync(ct));

    [HttpPost("{id:int}/validate")]
    public async Task<ActionResult<LoanValidationResultDto>> Validate(int id, ValidateLoanRequest request, CancellationToken ct)
    {
        var loan = await loans.GetAsync(id, ct);
        if (loan is null) return NotFound();
        try { return Ok(await validationClient.ValidateAsync(loan, request, ct)); }
        catch (ValidationServiceUnavailableException ex)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Validation Service unavailable", detail: ex.Message);
        }
    }
}
