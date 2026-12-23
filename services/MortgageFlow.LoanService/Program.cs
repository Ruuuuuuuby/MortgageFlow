using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MortgageFlow.LoanService.Data;
using MortgageFlow.LoanService.Domain;
using MortgageFlow.LoanService.Services;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("LoanDb")
    ?? throw new InvalidOperationException("ConnectionStrings:LoanDb must be configured through environment variables or appsettings.");
builder.Services.AddDbContext<LoanDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddScoped<ILoanService, LoanService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<IOutboxMessageFactory, OutboxMessageFactory>();
builder.Services.Configure<OutboxDispatcherOptions>(builder.Configuration.GetSection("Outbox"));
builder.Services.AddScoped<OutboxStore>();
builder.Services.AddSingleton<OutboxRetryPolicy>();
builder.Services.AddHttpClient<IIntegrationEventClient, IntegrationEventClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["IntegrationService:BaseUrl"] ?? "http://integration-service:8080");
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddScoped<OutboxDispatchProcessor>();
builder.Services.AddHostedService<OutboxDispatcher>();
builder.Services.AddHttpClient<ILoanValidationClient, LoanValidationClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ValidationService:BaseUrl"] ?? "http://validation-service:8080");
    client.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck<LoanDbContext>("database", tags: ["ready"]);

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<LoanDbContext>();
    await db.Database.MigrateAsync();
    await SeedSampleDataAsync(db);
}

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.MapControllers();
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
app.MapGet("/api/info", () => new { Service = "MortgageFlow.LoanService", Version = "1.0.0", Status = "Running", Timestamp = DateTime.UtcNow });
app.Run();

static async Task SeedSampleDataAsync(LoanDbContext db)
{
    if (await db.Loans.AnyAsync()) return;
    var borrower = new Borrower { FirstName = "Avery", LastName = "Morgan", Email = "avery.morgan@example.test" };
    var loan = new Loan { LoanNumber = "MF-DEMO-0001", Borrower = borrower, LoanStatusId = 1, Principal = 425000m, InterestRate = 6.375m, TermMonths = 360, PropertyAddress = "1842 Cedar Ridge Lane, Portland, OR" };
    db.Loans.Add(loan);
    db.LoanStatusHistories.Add(new LoanStatusHistory { Loan = loan, LoanStatusId = 1 });
    db.AuditLogs.Add(new AuditLog { Loan = loan, Action = "Created", Details = "Fictional portfolio demonstration record." });
    await db.SaveChangesAsync();
}

public sealed class ProblemExceptionHandler(ILogger<ProblemExceptionHandler> logger, IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is DbUpdateConcurrencyException)
        {
            logger.LogInformation("Optimistic concurrency conflict.");
            httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
            await WriteProblem(httpContext, problemDetailsService, 409, "Concurrency conflict", "The record changed after it was read. Reload the latest record and retry your change.", cancellationToken);
            return true;
        }
        if (exception is DbUpdateException updateException)
        {
            var sql = updateException.InnerException as Microsoft.Data.SqlClient.SqlException;
            var status = sql?.Number is 2601 or 2627 or 547 ? StatusCodes.Status409Conflict : sql?.IsTransient == true ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status500InternalServerError;
            logger.Log(status >= 500 ? LogLevel.Error : LogLevel.Warning, "Database write failed with SQL classification {SqlNumber} and HTTP status {StatusCode}.", sql?.Number, status);
            httpContext.Response.StatusCode = status;
            var title = status == 409 ? "Data conflict" : status == 503 ? "Database unavailable" : "Database operation failed";
            var detail = status == 409 ? "The request conflicts with current data or a database constraint." : status == 503 ? "The database is temporarily unavailable." : "The database operation could not be completed.";
            await WriteProblem(httpContext, problemDetailsService, status, title, detail, cancellationToken);
            return true;
        }
        logger.LogError(exception, "Unhandled request exception.");
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await WriteProblem(httpContext, problemDetailsService, 500, "An unexpected error occurred.", null, cancellationToken);
        return true;
    }

    private static async Task WriteProblem(HttpContext context, IProblemDetailsService service, int status, string title, string? detail, CancellationToken cancellationToken)
    {
        var correlationId = context.Request.Headers["X-Correlation-ID"].ToString();
        if (string.IsNullOrWhiteSpace(correlationId)) correlationId = context.TraceIdentifier;
        context.Response.Headers["X-Correlation-ID"] = correlationId;
        await service.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails { Status = status, Title = title, Detail = detail, Extensions = { ["correlationId"] = correlationId } }
        });
    }
}

public partial class Program { }
