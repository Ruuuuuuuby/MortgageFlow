using Microsoft.AspNetCore.Mvc;
using MortgageFlow.ValidationService.Calculations;
using MortgageFlow.ValidationService.Contracts;
using MortgageFlow.ValidationService.Validation;

namespace MortgageFlow.ValidationService.Controllers;

[ApiController]
[Route("api/validation")]
public sealed class ValidationController(LoanValidationEngine engine, MortgageCalculator calculator, ILogger<ValidationController> logger) : ControllerBase
{
    [HttpGet("rules")]
    public ActionResult<IReadOnlyList<ValidationRuleDescriptor>> Rules() => Ok(engine.DescribeRules());

    [HttpPost("evaluate")]
    [ProducesResponseType<ValidationResponse>(StatusCodes.Status200OK)]
    public ActionResult<ValidationResponse> Evaluate(LoanValidationRequest request)
    {
        logger.LogInformation("Evaluating demonstration loan rules for loan {LoanNumber}", request.LoanNumber);
        return Ok(engine.Evaluate(request));
    }

    [HttpPost("calculate-ltv")]
    public ActionResult<CalculationResponse> CalculateLtv(CalculationRequest request)
    {
        var result = calculator.CalculateLtv(request.LoanAmount, request.PropertyValue);
        var response = new CalculationResponse(result.Success, "LTV percent", result.Value, result.Error);
        return result.Success ? Ok(response) : BadRequest(response);
    }

    [HttpPost("calculate-payment")]
    public ActionResult<CalculationResponse> CalculatePayment(CalculationRequest request)
    {
        var result = calculator.CalculateMonthlyPrincipalAndInterest(request.LoanAmount, request.AnnualInterestRate, request.LoanTermMonths);
        var response = new CalculationResponse(result.Success, "Monthly principal and interest", result.Value, result.Error);
        return result.Success ? Ok(response) : BadRequest(response);
    }

    [HttpPost("calculate-dti")]
    public ActionResult<CalculationResponse> CalculateDti(CalculationRequest request)
    {
        var payment = calculator.CalculateMonthlyPrincipalAndInterest(request.LoanAmount, request.AnnualInterestRate, request.LoanTermMonths);
        if (!payment.Success) return BadRequest(new CalculationResponse(false, "DTI percent", null, payment.Error));
        var housing = calculator.CalculateTotalMonthlyHousingExpenses(payment.Value, request.MonthlyPropertyTaxes, request.MonthlyInsurance, request.MonthlyHoa);
        if (!housing.Success) return BadRequest(new CalculationResponse(false, "DTI percent", null, housing.Error));
        var dti = calculator.CalculateDti(request.GrossMonthlyIncome, request.MonthlyDebtPayments, housing.Value);
        var response = new CalculationResponse(dti.Success, "DTI percent", dti.Value, dti.Error);
        return dti.Success ? Ok(response) : BadRequest(response);
    }
}
