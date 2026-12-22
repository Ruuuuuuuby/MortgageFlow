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
builder.Services.AddHealthChecks().AddDbContextCheck<LoanDbContext>("database");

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
app.MapHealthChecks("/health");
app.MapHealthChecks("/health/ready");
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
        if (exception is DbUpdateException)
        {
            logger.LogWarning(exception, "Database constraint rejected a loan request.");
            httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
            await problemDetailsService.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = new ProblemDetails { Status = 409, Title = "Conflict", Detail = "The request conflicts with existing loan data or a database constraint." } });
            return true;
        }
        logger.LogError(exception, "Unhandled request exception.");
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await problemDetailsService.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = new ProblemDetails { Status = 500, Title = "An unexpected error occurred." } });
        return true;
    }
}

public partial class Program { }
