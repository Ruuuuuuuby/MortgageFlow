using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using MortgageFlow.IntegrationService.Data;
using MortgageFlow.IntegrationService.Domain;
using MortgageFlow.IntegrationService.Services;
using Xunit;

namespace MortgageFlow.IntegrationService.Tests;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        var connection = Environment.GetEnvironmentVariable("INTEGRATION_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connection)) { Skip = "Set INTEGRATION_TEST_CONNECTION to an isolated SQL Server PhaseF test database."; return; }
        var database = new SqlConnectionStringBuilder(connection).InitialCatalog;
        if (!database.Contains("PhaseF_Test", StringComparison.OrdinalIgnoreCase) && !database.EndsWith("_CI", StringComparison.OrdinalIgnoreCase))
            Skip = "Refusing to run SQL Server-backed tests unless the database name contains PhaseF_Test or ends in _CI.";
    }
}

public sealed class SqlServerDatabaseTests
{
    private static string Connection => Environment.GetEnvironmentVariable("INTEGRATION_TEST_CONNECTION")!;
    private static DbContextOptions<IntegrationDbContext> DbOptions() => new DbContextOptionsBuilder<IntegrationDbContext>().UseSqlServer(Connection).Options;
    private static IntegrationJobStore Store(IntegrationDbContext db) => new(db, new RetryPolicy(Options.Create(new IntegrationWorkerOptions { MaxAttempts = 5, LeaseTimeoutSeconds = 30, BaseRetryDelaySeconds = 1, MaxRetryDelaySeconds = 10 })), Options.Create(new IntegrationWorkerOptions { MaxAttempts = 5, LeaseTimeoutSeconds = 30, BaseRetryDelaySeconds = 1, MaxRetryDelaySeconds = 10 }));
    private static string Key() => "sql-test:" + Guid.NewGuid().ToString("N");

    [SqlServerFact]
    public async Task ConcurrentDuplicateSyncRequestsUseOneDatabaseJob()
    {
        await using var setup = new IntegrationDbContext(DbOptions());
        await setup.Database.MigrateAsync();
        var key = Key();
        var loanId = Random.Shared.Next(700_000, 900_000);
        async Task<(long Id, bool Created)> Create()
        {
            await using var db = new IntegrationDbContext(DbOptions());
            var result = await Store(db).CreateOrGetAsync(loanId, "MF-SQL-TEST", key, Guid.NewGuid().ToString("D"), CancellationToken.None);
            return (result.Job.Id, result.Created);
        }
        try
        {
            var results = await Task.WhenAll(Create(), Create());
            Assert.Single(results.Select(x => x.Id).Distinct());
            Assert.Single(results, x => x.Created);
        }
        finally
        {
            await setup.IntegrationJobs.Where(x => x.LoanId == loanId && x.LoanNumber == "MF-SQL-TEST").ExecuteDeleteAsync();
        }
    }

    [SqlServerFact]
    public async Task ConcurrentSqlClaimsReturnAJobToOnlyOneWorker()
    {
        await using var setup = new IntegrationDbContext(DbOptions());
        await setup.Database.MigrateAsync();
        var job = new IntegrationJob { LoanId = Random.Shared.Next(700_000, 900_000), LoanNumber = "MF-SQL-CLAIM", IdempotencyKey = Key(), OperationType = "SQLClaimTest", Status = IntegrationJobStatus.Pending, MaxAttempts = 3, CorrelationId = Guid.NewGuid().ToString("D") };
        setup.IntegrationJobs.Add(job); await setup.SaveChangesAsync();
        try
        {
            async Task<long?> Claim()
            {
                await using var db = new IntegrationDbContext(DbOptions());
                return (await Store(db).ClaimNextAsync(CancellationToken.None))?.Id;
            }
            var claims = await Task.WhenAll(Claim(), Claim());
            Assert.Single(claims, x => x == job.Id);
            Assert.Single(claims, x => x is null);
            Assert.Equal(IntegrationJobStatus.Processing, (await setup.IntegrationJobs.AsNoTracking().SingleAsync(x => x.Id == job.Id)).Status);
        }
        finally { await setup.IntegrationJobs.Where(x => x.Id == job.Id).ExecuteDeleteAsync(); }
    }

    [SqlServerFact]
    public async Task RecoveryMovesExpiredProcessingLeaseToRetryAndClosesAttempt()
    {
        await using var db = new IntegrationDbContext(DbOptions());
        await db.Database.MigrateAsync();
        var job = new IntegrationJob { LoanId = Random.Shared.Next(700_000, 900_000), LoanNumber = "MF-SQL-LEASE", IdempotencyKey = Key(), Status = IntegrationJobStatus.Processing, AttemptCount = 1, MaxAttempts = 3, UpdatedAt = DateTime.UtcNow.AddHours(-1), CorrelationId = Guid.NewGuid().ToString("D") };
        var attempt = new IntegrationAttempt { IntegrationJob = job, AttemptNumber = 1, StartedAt = DateTime.UtcNow.AddHours(-1) };
        db.Add(job); db.Add(attempt); await db.SaveChangesAsync();
        try
        {
            await Store(db).RecoverAbandonedAsync(CancellationToken.None);
            var recovered = await db.IntegrationJobs.AsNoTracking().SingleAsync(x => x.Id == job.Id);
            var recoveredAttempt = await db.IntegrationAttempts.AsNoTracking().SingleAsync(x => x.Id == attempt.Id);
            Assert.Equal(IntegrationJobStatus.RetryScheduled, recovered.Status);
            Assert.NotNull(recoveredAttempt.CompletedAt);
            Assert.Equal("Processing lease expired; outcome is unknown.", recoveredAttempt.SanitizedErrorMessage);
        }
        finally { await db.IntegrationJobs.Where(x => x.Id == job.Id).ExecuteDeleteAsync(); }
    }
}
