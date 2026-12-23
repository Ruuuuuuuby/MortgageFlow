using System.Diagnostics;

namespace MortgageFlow.ApiGateway;

public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers["X-Correlation-ID"].FirstOrDefault();
        if (!Guid.TryParse(correlationId, out _)) correlationId = Guid.NewGuid().ToString("D");
        context.TraceIdentifier = correlationId;
        context.Request.Headers["X-Correlation-ID"] = correlationId;
        context.Response.Headers["X-Correlation-ID"] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers["X-Correlation-ID"] = correlationId;
            return Task.CompletedTask;
        });
        var timer = Stopwatch.StartNew();
        try { await next(context); }
        finally { logger.LogInformation("Gateway request {CorrelationId} {Method} {Route} completed {StatusCode} in {DurationMs}ms", correlationId, context.Request.Method, context.Request.Path, context.Response.StatusCode, timer.ElapsedMilliseconds); }
    }
}
