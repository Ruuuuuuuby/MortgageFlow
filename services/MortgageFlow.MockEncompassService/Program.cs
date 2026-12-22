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
builder.Services.AddHealthChecks();

var app = builder.Build();
app.UseExceptionHandler();
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
app.UseMiddleware<MockAuthMiddleware>();
app.UseMiddleware<MockFaultMiddleware>();
app.MapControllers();
app.MapHealthChecks("/health");
app.MapGet("/api/info", () => new { Service = "MortgageFlow.MockEncompassService", Version = "1.0.0", Status = "Running", EducationalMock = true, DataPersistence = "In-memory; reset on process restart" });
app.Run();

public partial class Program { }
