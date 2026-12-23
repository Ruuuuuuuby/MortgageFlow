using MortgageFlow.MockEncompassService.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddJsonConsole();
builder.Services.Configure<MockAuthOptions>(builder.Configuration.GetSection("MockAuth"));
builder.Services.AddSingleton<MockTokenRegistry>();
builder.Services.AddSingleton<MockExternalState>();
builder.Services.AddSingleton<MockFaultPlan>();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddCheck<MockStateHealthCheck>("mock-state");

var app = builder.Build();
app.UseExceptionHandler();
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
app.UseMiddleware<MockAuthMiddleware>();
app.UseMiddleware<MockFaultMiddleware>();
app.MapControllers();
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = check => check.Name == "mock-state" });
app.MapGet("/api/info", () => new { Service = "MortgageFlow.MockEncompassService", Version = "1.0.0", Status = "Running", EducationalMock = true, DataPersistence = "SQLite" });
app.Run();

public partial class Program { }

public sealed class MockStateHealthCheck(MockExternalState state) : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(state.IsReady ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("SQLite state is ready.") : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("SQLite state is unavailable."));
}
