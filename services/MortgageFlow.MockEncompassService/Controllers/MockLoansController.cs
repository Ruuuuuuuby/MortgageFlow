using Microsoft.AspNetCore.Mvc;
using MortgageFlow.MockEncompassService.Contracts;
using MortgageFlow.MockEncompassService.Services;

namespace MortgageFlow.MockEncompassService.Controllers;

[ApiController]
[Route("api/loans")]
public sealed class MockLoansController(MockExternalState state, ILogger<MockLoansController> logger) : ControllerBase
{
    [HttpPost]
    public ActionResult<ExternalLoanResponse> CreateLoan(ExternalLoanRequest request)
    {
        if (!Request.Headers.TryGetValue("Idempotency-Key", out var key) || string.IsNullOrWhiteSpace(key)) { ModelState.AddModelError("Idempotency-Key", "Required for safe external loan creation."); return ValidationProblem(ModelState); }
        var result = state.CreateLoan(request, key.ToString());
        logger.LogInformation("Mock external loan {ExternalLoanId} {CreateResult}", result.Loan.ExternalLoanId, result.Created ? "created" : "returned-idempotently");
        var response = Map(result.Loan);
        return result.Created ? CreatedAtAction(nameof(GetLoan), new { externalLoanId = response.ExternalLoanId }, response) : Ok(response);
    }

    [HttpGet("{externalLoanId}")]
    public ActionResult<ExternalLoanResponse> GetLoan(string externalLoanId)
    {
        var loan = state.GetLoan(externalLoanId);
        return loan is null ? NotFound() : Ok(Map(loan));
    }

    [HttpPut("{externalLoanId}")]
    public ActionResult<ExternalLoanResponse> UpdateLoan(string externalLoanId, ExternalLoanRequest request)
    {
        var loan = state.UpdateLoan(externalLoanId, request);
        return loan is null ? NotFound() : Ok(Map(loan));
    }

    [HttpGet("{externalLoanId}/borrower")]
    public ActionResult<ExternalBorrowerResponse> GetBorrower(string externalLoanId)
    {
        var borrower = state.GetBorrower(externalLoanId);
        return borrower is null ? NotFound() : Ok(new ExternalBorrowerResponse(borrower.ExternalBorrowerId, borrower.FirstName, borrower.LastName, borrower.Email));
    }

    [HttpPut("{externalLoanId}/borrower")]
    public ActionResult<ExternalBorrowerResponse> UpdateBorrower(string externalLoanId, ExternalBorrowerUpdateRequest request)
    {
        var borrower = state.UpdateBorrower(externalLoanId, request);
        return borrower is null ? NotFound() : Ok(new ExternalBorrowerResponse(borrower.ExternalBorrowerId, borrower.FirstName, borrower.LastName, borrower.Email));
    }

    [HttpPost("{externalLoanId}/documents")]
    public ActionResult<DocumentMetadataResponse> CreateDocument(string externalLoanId, DocumentMetadataRequest request)
    {
        if (state.GetLoan(externalLoanId) is null) return NotFound();
        var document = state.AddDocument(externalLoanId, request);
        return CreatedAtAction(nameof(GetDocuments), new { externalLoanId }, document);
    }

    [HttpGet("{externalLoanId}/documents")]
    public ActionResult<IReadOnlyList<DocumentMetadataResponse>> GetDocuments(string externalLoanId)
    {
        if (state.GetLoan(externalLoanId) is null) return NotFound();
        return Ok(state.GetDocuments(externalLoanId));
    }

    private static ExternalLoanResponse Map(MockLoan loan) => new(loan.ExternalLoanId, loan.LoanNumber, loan.Status, loan.UpdatedAtUtc, loan.AggregateVersion);
}
