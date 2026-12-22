using Microsoft.AspNetCore.Mvc;
using MortgageFlow.MockEncompassService.Contracts;
using MortgageFlow.MockEncompassService.Services;

namespace MortgageFlow.MockEncompassService.Controllers;

[ApiController]
[Route("api/dev/faults")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class FaultControlController(MockFaultPlan plan, IWebHostEnvironment environment) : ControllerBase
{
    [HttpGet]
    public ActionResult<FaultPlanResponse> Get() => environment.IsDevelopment() ? Ok(plan.Snapshot) : NotFound();

    [HttpPost]
    public ActionResult<FaultPlanResponse> Configure(ConfigureFaultRequest request)
    {
        if (!environment.IsDevelopment()) return NotFound();
        if (!Enum.TryParse<MockFaultMode>(request.Mode, true, out var mode)) { ModelState.AddModelError("mode", "Mode must be TooManyRequests, InternalServerError, ServiceUnavailable, Timeout, or BadRequest."); return ValidationProblem(ModelState); }
        return Ok(plan.Configure(mode, request.FailNextRequests, request.TimeoutSeconds ?? 12));
    }

    [HttpPost("reset")]
    public IActionResult Reset() { if (!environment.IsDevelopment()) return NotFound(); plan.Reset(); return NoContent(); }
}
