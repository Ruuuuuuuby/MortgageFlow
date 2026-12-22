using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddProblemDetails();
builder.Services.AddCors(o => o.AddPolicy("frontend", p => p.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddHealthChecks();
builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
var app = builder.Build();
app.UseExceptionHandler();
app.UseCors("frontend");
app.Use(async (context, next) =>
{
    var correlationId = context.Request.Headers["X-Correlation-ID"].FirstOrDefault();
    if (!Guid.TryParse(correlationId, out _)) correlationId = Guid.NewGuid().ToString("D");
    context.TraceIdentifier = correlationId;
    context.Request.Headers["X-Correlation-ID"] = correlationId;
    context.Response.OnStarting(() => { context.Response.Headers["X-Correlation-ID"] = correlationId; return Task.CompletedTask; });
    var timer = Stopwatch.StartNew();
    try { await next(); }
    finally { app.Logger.LogInformation("Gateway request {CorrelationId} {Method} {Route} completed {StatusCode} in {DurationMs}ms", correlationId, context.Request.Method, context.Request.Path, context.Response.StatusCode, timer.ElapsedMilliseconds); }
});
app.MapHealthChecks("/health");
app.MapHealthChecks("/health/ready");
app.MapGet("/api/info", () => new { Service = "MortgageFlow.ApiGateway", Version = "1.0.0", Status = "Running" });
app.MapReverseProxy();
app.Run();
public partial class Program { }
