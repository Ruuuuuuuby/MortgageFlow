using Microsoft.EntityFrameworkCore;
using MortgageFlow.IntegrationService.Clients;
using MortgageFlow.IntegrationService.Data;
using MortgageFlow.IntegrationService.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddJsonConsole();
builder.Services.Configure<IntegrationWorkerOptions>(builder.Configuration.GetSection("IntegrationWorker"));
builder.Services.Configure<MockEncompassOptions>(builder.Configuration.GetSection("MockEncompass"));
var connection = builder.Configuration.GetConnectionString("IntegrationDb")
    ?? throw new InvalidOperationException("ConnectionStrings:IntegrationDb must be configured. Integration Service does not connect to LoanDb.");
builder.Services.AddDbContext<IntegrationDbContext>(options => options.UseSqlServer(connection));
builder.Services.AddHealthChecks().AddDbContextCheck<IntegrationDbContext>("integration-database", tags: ["ready"]);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<IntegrationExceptionHandler>();
builder.Services.AddControllers().AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddScoped<RetryPolicy>();
builder.Services.AddScoped<IntegrationJobStore>();
builder.Services.AddScoped<IntegrationJobProcessor>();
builder.Services.AddHttpClient<ILoanServiceClient, LoanServiceClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["LoanService:BaseUrl"] ?? "http://loan-service:8080");
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(builder.Configuration.GetValue("LoanService:RequestTimeoutSeconds", 8), 1, 60));
});
builder.Services.AddHttpClient("MockEncompassAuth", (sp, client) =>
{
    var config = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<MockEncompassOptions>>().Value;
    client.BaseAddress = new Uri(config.BaseUrl);
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(config.RequestTimeoutSeconds, 1, 60));
});
builder.Services.AddSingleton<IEncompassTokenProvider, EncompassTokenProvider>();
builder.Services.AddHttpClient<IEncompassClient, EncompassClient>((sp, client) =>
{
    var config = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<MockEncompassOptions>>().Value;
    client.BaseAddress = new Uri(config.BaseUrl);
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(config.RequestTimeoutSeconds, 1, 60));
});
builder.Services.AddHostedService<IntegrationWorker>();

var app = builder.Build();
if (app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<IntegrationDbContext>().Database.MigrateAsync();
}
app.UseExceptionHandler();
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
app.MapControllers();
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
app.MapGet("/api/info", () => new { Service = "MortgageFlow.IntegrationService", Version = "1.0.0", Status = "Running", DataOwner = "IntegrationDb" });
app.Run();

public sealed class IntegrationExceptionHandler(ILogger<IntegrationExceptionHandler> logger, IProblemDetailsService problemDetails) : Microsoft.AspNetCore.Diagnostics.IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        logger.LogError(exception, "Unhandled Integration Service request exception");
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await problemDetails.TryWriteAsync(new Microsoft.AspNetCore.Http.ProblemDetailsContext { HttpContext = context, ProblemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = 500, Title = "An unexpected integration service error occurred." } });
        return true;
    }
}

public partial class Program { }
