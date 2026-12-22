using Microsoft.AspNetCore.Mvc;
using MortgageFlow.ValidationService.Contracts;
using MortgageFlow.ValidationService.Simulator;

namespace MortgageFlow.ValidationService.Controllers;

[ApiController]
[Route("api/simulator")]
public sealed class SimulatorController(SimulatorService simulator) : ControllerBase
{
    [HttpPost("field-change")]
    public ActionResult<SimulatorResponse> FieldChange(SimulatorFieldChangeRequest request)
    {
        try { return Ok(simulator.FieldChange(request)); }
        catch (ArgumentException ex) { ModelState.AddModelError("fieldChange", ex.Message); return ValidationProblem(ModelState); }
    }

    [HttpPost("before-commit")]
    public ActionResult<SimulatorResponse> BeforeCommit(SimulatorBeforeCommitRequest request) => Ok(simulator.BeforeCommit(request));
}
