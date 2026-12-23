using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddProblemDetails();
builder.Services.AddCors(o => o.AddPolicy("frontend", p => p.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddHealthChecks();
builder.Services.AddHttpClient("health", client => client.Timeout = TimeSpan.FromSeconds(2));
builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
var app = builder.Build();
app.UseExceptionHandler();
app.UseCors("frontend");
app.UseMiddleware<MortgageFlow.ApiGateway.CorrelationIdMiddleware>();
app.MapHealthChecks("/health");
app.MapHealthChecks("/health/ready");
app.MapGet("/api/info", () => new { Service = "MortgageFlow.ApiGateway", Version = "1.0.0", Status = "Running" });
app.MapGet("/api/health/services", async (IHttpClientFactory factory, CancellationToken ct) =>
{
    var destinations = new[] { (Name: "Loan Service", Url: "http://loan-service:8080/health/ready"), (Name: "Validation Service", Url: "http://validation-service:8080/health"), (Name: "Integration Service", Url: "http://integration-service:8080/health/ready"), (Name: "Mock Encompass Service", Url: "http://mock-encompass-service:8080/health/ready") };
    var client = factory.CreateClient("health");
    var results = await Task.WhenAll(destinations.Select(async service =>
    {
        try { using var response = await client.GetAsync(service.Url, ct); return new { service.Name, Status = response.IsSuccessStatusCode ? "Healthy" : "Unavailable", Detail = $"HTTP {(int)response.StatusCode}" }; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return new { service.Name, Status = "Unavailable", Detail = "Readiness endpoint could not be reached." }; }
    }));
    return Results.Ok(results);
});
app.MapReverseProxy();
app.Run();
public partial class Program { }
