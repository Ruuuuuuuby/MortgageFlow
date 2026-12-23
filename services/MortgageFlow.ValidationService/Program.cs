using MortgageFlow.ValidationService.Calculations;
using MortgageFlow.ValidationService.Simulator;
using MortgageFlow.ValidationService.Validation;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddJsonConsole();
builder.Services.Configure<ValidationThresholds>(builder.Configuration.GetSection("ValidationThresholds"));
builder.Services.AddSingleton<MortgageCalculator>();
builder.Services.AddScoped<ILoanValidationRule, RequiredFieldsRule>();
builder.Services.AddScoped<ILoanValidationRule, LoanAmountRule>();
builder.Services.AddScoped<ILoanValidationRule, IncomeRule>();
builder.Services.AddScoped<ILoanValidationRule, FinancialInputsRule>();
builder.Services.AddScoped<ILoanValidationRule, DtiRule>();
builder.Services.AddScoped<ILoanValidationRule, LtvRule>();
builder.Services.AddScoped<ILoanValidationRule, CreditScoreRule>();
builder.Services.AddScoped<ILoanValidationRule, InformationRule>();
builder.Services.AddScoped<LoanValidationEngine>();
builder.Services.AddScoped<SimulatorService>();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ValidationExceptionHandler>();
builder.Services.AddHealthChecks();

var app = builder.Build();
app.UseExceptionHandler();
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
app.MapControllers();
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapGet("/api/info", () => new { Service = "MortgageFlow.ValidationService", Version = "1.0.0", Status = "Running", Stateless = true });
app.Run();

public sealed class ValidationExceptionHandler(ILogger<ValidationExceptionHandler> logger, IProblemDetailsService problemDetails) : Microsoft.AspNetCore.Diagnostics.IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        logger.LogError(exception, "Unhandled validation service exception");
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await problemDetails.TryWriteAsync(new Microsoft.AspNetCore.Http.ProblemDetailsContext { HttpContext = context, ProblemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = 500, Title = "An unexpected validation service error occurred." } });
        return true;
    }
}

public partial class Program { }
