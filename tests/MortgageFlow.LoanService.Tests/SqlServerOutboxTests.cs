using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using MortgageFlow.LoanService.Contracts;
using MortgageFlow.LoanService.Data;
using MortgageFlow.LoanService.Domain;
using MortgageFlow.LoanService.Services;

namespace MortgageFlow.LoanService.Tests;

public sealed class LoanDbSqlServerFactAttribute : FactAttribute
{
    public LoanDbSqlServerFactAttribute()
    {
        var connection = Environment.GetEnvironmentVariable("LOANDB_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connection)) { Skip = "Set LOANDB_TEST_CONNECTION to an isolated SQL Server PhaseF test database."; return; }
        var database = new SqlConnectionStringBuilder(connection).InitialCatalog;
        if (!database.Contains("PhaseF_Test", StringComparison.OrdinalIgnoreCase) && !database.EndsWith("_CI", StringComparison.OrdinalIgnoreCase))
            Skip = "Refusing to run destructive cleanup-capable tests unless the database name contains PhaseF_Test or ends with _CI.";
    }
}

public sealed class SqlServerOutboxTests
{
    private static string Connection => Environment.GetEnvironmentVariable("LOANDB_TEST_CONNECTION")!;
    private static DbContextOptions<LoanDbContext> OptionsForDb() => new DbContextOptionsBuilder<LoanDbContext>().UseSqlServer(Connection).Options;
    private static CreateLoanRequest Request(string suffix) => new("MF-PHASEF-" + suffix, "Fictional", "Borrower", $"phasef-{suffix}@example.test", 325000m, 6.25m, 360, "42 Demo Street, Portland, OR");
    private static MortgageFlow.LoanService.Services.LoanService MakeService(LoanDbContext db) => new MortgageFlow.LoanService.Services.LoanService(db, new OutboxMessageFactory(Options.Create(new OutboxDispatcherOptions { MaxAttempts = 5 })), new HttpContextAccessor());

    [LoanDbSqlServerFact]
    public async Task Create_persists_loan_audit_and_outbox_and_unchanged_or_stale_updates_add_no_events()
    {
        var request = Request(Guid.NewGuid().ToString("N")[..10]);
        await using var setup = new LoanDbContext(OptionsForDb());
        await setup.Database.MigrateAsync();
        try
        {
            LoanResponse created;
            await using (var db = new LoanDbContext(OptionsForDb())) created = await MakeService(db).CreateAsync(request, default);
            var initial = await setup.Loans.AsNoTracking().SingleAsync(x => x.Id == created.Id);
            Assert.Equal(1, await setup.AuditLogs.CountAsync(x => x.LoanId == created.Id));
            Assert.Equal("LoanCreated", await setup.OutboxMessages.Where(x => x.AggregateId == created.Id).Select(x => x.EventType).SingleAsync());
            var count = await setup.OutboxMessages.CountAsync(x => x.AggregateId == created.Id);
            var unchanged = new UpdateLoanRequest(created.Principal, created.InterestRate, created.TermMonths, created.PropertyAddress, created.LoanStatusId, created.RowVersion);
            await using (var db = new LoanDbContext(OptionsForDb())) await MakeService(db).UpdateAsync(created.Id, unchanged, default);
            Assert.Equal(count, await setup.OutboxMessages.CountAsync(x => x.AggregateId == created.Id));
            await using (var db = new LoanDbContext(OptionsForDb())) await MakeService(db).UpdateAsync(created.Id, unchanged with { Principal = 326000m }, default);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () =>
            {
                await using var db = new LoanDbContext(OptionsForDb());
                await MakeService(db).UpdateAsync(created.Id, unchanged with { Principal = 327000m }, default);
            });
            Assert.Equal(count + 1, await setup.OutboxMessages.CountAsync(x => x.AggregateId == created.Id));
        }
        finally { await Cleanup(request.LoanNumber, request.BorrowerEmail); }
    }


    [LoanDbSqlServerFact]
    public async Task Failed_outbox_construction_rolls_back_loan_and_audit()
    {
        var request = Request(Guid.NewGuid().ToString("N")[..10]);
        await using var db = new LoanDbContext(OptionsForDb());
        await db.Database.MigrateAsync();
        var service = new MortgageFlow.LoanService.Services.LoanService(db, new ThrowingOutboxFactory(), new HttpContextAccessor());
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(request, default));
            Assert.False(await db.Loans.AnyAsync(x => x.LoanNumber == request.LoanNumber));
            Assert.False(await db.Borrowers.AnyAsync(x => x.Email == request.BorrowerEmail));
            Assert.False(await db.OutboxMessages.AnyAsync(x => x.EventType == "LoanCreated" && x.Payload.Contains(request.LoanNumber)));
        }
        finally { await Cleanup(request.LoanNumber, request.BorrowerEmail); }
    }

    [LoanDbSqlServerFact]
    public async Task Concurrent_claims_are_unique_and_old_claim_token_cannot_complete_recovered_message()
    {
        await using var setup = new LoanDbContext(OptionsForDb());
        await setup.Database.MigrateAsync();
        var eventId = Guid.NewGuid();
        var row = new OutboxMessage { EventId = eventId, EventType = "LoanCreated", AggregateId = 987654321, AggregateVersion = DateTime.UtcNow.Ticks, Payload = "{}", MaxAttempts = 5, CorrelationId = Guid.NewGuid().ToString("D") };
        setup.OutboxMessages.Add(row); await setup.SaveChangesAsync();
        try
        {
            var policy = new OutboxRetryPolicy(Options.Create(new OutboxDispatcherOptions { BaseRetryDelaySeconds = 1, MaxRetryDelaySeconds = 10 }));
            async Task<OutboxMessage?> Claim() { await using var db = new LoanDbContext(OptionsForDb()); return await new OutboxStore(db, policy, Options.Create(new OutboxDispatcherOptions { LeaseTimeoutSeconds = 30 })).ClaimNextAsync(Guid.NewGuid().ToString("N"), default); }
            var claims = await Task.WhenAll(Claim(), Claim());
            var claimed = Assert.Single(claims, x => x is not null)!;
            Assert.Single(claims, x => x is null);
            var oldToken = claimed.ClaimToken!.Value;
            await setup.OutboxMessages.Where(x => x.Id == row.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAt, DateTime.UtcNow.AddSeconds(-1)));
            await using (var db = new LoanDbContext(OptionsForDb())) await new OutboxStore(db, policy, Options.Create(new OutboxDispatcherOptions { LeaseTimeoutSeconds = 30 })).RecoverExpiredLeasesAsync(default);
            // Recovery applies backoff; expire only this isolated synthetic row so the replacement claim can exercise fencing immediately.
            await setup.OutboxMessages.Where(x => x.Id == row.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.NextRetryAt, DateTime.UtcNow.AddSeconds(-1)));
            OutboxMessage? replacement;
            await using (var db = new LoanDbContext(OptionsForDb())) replacement = await new OutboxStore(db, policy, Options.Create(new OutboxDispatcherOptions { LeaseTimeoutSeconds = 30 })).ClaimNextAsync("replacement", default);
            Assert.NotNull(replacement);
            Assert.NotEqual(oldToken, replacement!.ClaimToken);
            await using var staleDb = new LoanDbContext(OptionsForDb());
            Assert.False(await new OutboxStore(staleDb, policy, Options.Create(new OutboxDispatcherOptions())).MarkPublishedAsync(row.Id, oldToken, 202, default));
            var current = await staleDb.OutboxMessages.AsNoTracking().SingleAsync(x => x.Id == row.Id);
            await using (var deadDb = new LoanDbContext(OptionsForDb()))
            {
                var store = new OutboxStore(deadDb, policy, Options.Create(new OutboxDispatcherOptions { MaxAttempts = 5 }));
                Assert.True(await store.MarkFailedAsync(current, 400, "permanent synthetic error", null, null, default));
                Assert.Equal(OutboxStatus.DeadLettered, await deadDb.OutboxMessages.Where(x => x.Id == row.Id).Select(x => x.Status).SingleAsync());
                Assert.True(await store.RetryManuallyAsync(row.Id, default));
                Assert.Equal(OutboxStatus.Pending, await deadDb.OutboxMessages.Where(x => x.Id == row.Id).Select(x => x.Status).SingleAsync());
            }
        }
        finally { await setup.OutboxMessages.Where(x => x.EventId == eventId).ExecuteDeleteAsync(); }
    }

    private sealed class ThrowingOutboxFactory : IOutboxMessageFactory
    {
        public OutboxMessage Create(string eventType, int loanId, long aggregateVersion, string correlationId) => throw new InvalidOperationException("synthetic test failure after initial save");
    }

    private static async Task Cleanup(string loanNumber, string email)
    {
        await using var db = new LoanDbContext(OptionsForDb());
        var id = await db.Loans.Where(x => x.LoanNumber == loanNumber).Select(x => (int?)x.Id).SingleOrDefaultAsync();
        if (id is not null)
        {
            await db.OutboxMessages.Where(x => x.AggregateId == id).ExecuteDeleteAsync();
            await db.AuditLogs.Where(x => x.LoanId == id).ExecuteDeleteAsync();
            await db.LoanStatusHistories.Where(x => x.LoanId == id).ExecuteDeleteAsync();
            await db.Loans.Where(x => x.Id == id).ExecuteDeleteAsync();
        }
        await db.Borrowers.Where(x => x.Email == email).ExecuteDeleteAsync();
    }
}
