using Microsoft.EntityFrameworkCore;
using MortgageFlow.LoanService.Contracts;
using MortgageFlow.LoanService.Data;
using MortgageFlow.LoanService.Domain;

namespace MortgageFlow.LoanService.Services;

public sealed class LoanService(LoanDbContext db, IOutboxMessageFactory outboxFactory, IHttpContextAccessor httpContextAccessor) : ILoanService
{
    private static LoanResponse Map(Loan x) => new(x.Id, x.LoanNumber, x.BorrowerId, $"{x.Borrower.FirstName} {x.Borrower.LastName}", x.Borrower.Email, x.LoanStatusId, x.LoanStatus.Name, x.Principal, x.InterestRate, x.TermMonths, x.PropertyAddress, x.CreatedAtUtc, x.UpdatedAtUtc, Convert.ToBase64String(x.RowVersion));

    public async Task<LoanResponse> CreateAsync(CreateLoanRequest r, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var borrower = await db.Borrowers.SingleOrDefaultAsync(x => x.Email == r.BorrowerEmail.Trim().ToLower(), ct);
        if (borrower is null)
        {
            borrower = new Borrower { FirstName = r.BorrowerFirstName.Trim(), LastName = r.BorrowerLastName.Trim(), Email = r.BorrowerEmail.Trim().ToLowerInvariant() };
            db.Borrowers.Add(borrower);
        }
        else { borrower.FirstName = r.BorrowerFirstName.Trim(); borrower.LastName = r.BorrowerLastName.Trim(); }

        var now = DateTime.UtcNow;
        var pendingStatus = await db.LoanStatuses.SingleAsync(x => x.Id == 1, ct);
        var loan = new Loan { LoanNumber = r.LoanNumber.Trim(), Borrower = borrower, LoanStatus = pendingStatus, Principal = r.Principal, InterestRate = r.InterestRate, TermMonths = r.TermMonths, PropertyAddress = r.PropertyAddress.Trim(), CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Loans.Add(loan);
        db.LoanStatusHistories.Add(new LoanStatusHistory { Loan = loan, LoanStatusId = 1, ChangedAtUtc = now });
        db.AuditLogs.Add(new AuditLog { Loan = loan, Action = "Created", Details = "Loan created with Pending status.", OccurredAtUtc = now });
        await db.SaveChangesAsync(ct);
        db.OutboxMessages.Add(outboxFactory.Create("LoanCreated", loan.Id, LoanVersion.FromRowVersion(loan.RowVersion), CorrelationId()));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Map(loan);
    }

    public async Task<LoanListResponse> ListAsync(string? search, int? statusId, int page, int pageSize, CancellationToken ct)
    {
        IQueryable<Loan> query = db.Loans.AsNoTracking().Include(x => x.Borrower).Include(x => x.LoanStatus);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.LoanNumber.Contains(term) || x.Borrower.FirstName.Contains(term) || x.Borrower.LastName.Contains(term) || x.Borrower.Email.Contains(term) || x.PropertyAddress.Contains(term));
        }
        if (statusId.HasValue) query = query.Where(x => x.LoanStatusId == statusId.Value);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new LoanListResponse(items.Select(Map).ToArray(), page, pageSize, total);
    }

    public async Task<LoanResponse?> GetAsync(int id, CancellationToken ct)
    {
        var loan = await db.Loans.AsNoTracking().Include(x => x.Borrower).Include(x => x.LoanStatus).SingleOrDefaultAsync(x => x.Id == id, ct);
        return loan is null ? null : Map(loan);
    }

    public async Task<LoanResponse?> UpdateAsync(int id, UpdateLoanRequest r, CancellationToken ct)
    {
        byte[] expected;
        try { expected = Convert.FromBase64String(r.RowVersion); }
        catch (FormatException) { throw new ArgumentException("RowVersion must be valid base64.", nameof(r)); }
        if (expected.Length != 8) throw new ArgumentException("RowVersion must contain an 8-byte SQL Server rowversion.", nameof(r));

        var loan = await db.Loans.Include(x => x.Borrower).Include(x => x.LoanStatus).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (loan is null) return null;
        if (!expected.SequenceEqual(loan.RowVersion)) throw new DbUpdateConcurrencyException("Loan was changed after the supplied RowVersion was read.");
        var propertyAddress = r.PropertyAddress.Trim();
        var changed = loan.Principal != r.Principal || loan.InterestRate != r.InterestRate || loan.TermMonths != r.TermMonths || loan.PropertyAddress != propertyAddress || loan.LoanStatusId != r.LoanStatusId;
        if (!changed) return Map(loan);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Entry(loan).Property(x => x.RowVersion).OriginalValue = expected;
        var previousStatus = loan.LoanStatusId;
        loan.Principal = r.Principal; loan.InterestRate = r.InterestRate; loan.TermMonths = r.TermMonths; loan.PropertyAddress = propertyAddress; loan.LoanStatusId = r.LoanStatusId; loan.UpdatedAtUtc = DateTime.UtcNow;
        if (previousStatus != r.LoanStatusId) db.LoanStatusHistories.Add(new LoanStatusHistory { LoanId = id, LoanStatusId = r.LoanStatusId, ChangedAtUtc = DateTime.UtcNow });
        db.AuditLogs.Add(new AuditLog { LoanId = id, Action = "Updated", Details = $"Status changed from {previousStatus} to {r.LoanStatusId}.", OccurredAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        db.OutboxMessages.Add(outboxFactory.Create("LoanUpdated", loan.Id, LoanVersion.FromRowVersion(loan.RowVersion), CorrelationId()));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await db.Entry(loan).Reference(x => x.LoanStatus).LoadAsync(ct);
        return Map(loan);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken ct)
    {
        var loan = await db.Loans.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (loan is null) return false;
        db.AuditLogs.Add(new AuditLog { LoanId = id, Action = "Deleted", Details = "Loan deleted.", OccurredAtUtc = DateTime.UtcNow });
        db.Loans.Remove(loan);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<AuditLogResponse>?> GetAuditAsync(int id, CancellationToken ct)
    {
        if (!await db.Loans.AnyAsync(x => x.Id == id, ct)) return null;
        return await db.AuditLogs.AsNoTracking().Where(x => x.LoanId == id).OrderByDescending(x => x.OccurredAtUtc).Select(x => new AuditLogResponse(x.Id, x.Action, x.Details, x.OccurredAtUtc)).ToListAsync(ct);
    }

    public async Task<LoanStatisticsResponse> GetStatisticsAsync(CancellationToken ct)
    {
        var grouped = await db.Loans.AsNoTracking().GroupBy(x => x.LoanStatusId).Select(g => new { StatusId = g.Key, Count = g.Count(), Principal = g.Sum(x => x.Principal) }).ToListAsync(ct);
        return new LoanStatisticsResponse(grouped.Sum(x => x.Count), grouped.Sum(x => x.Principal), grouped.Where(x => x.StatusId == 1).Sum(x => x.Count), grouped.Where(x => x.StatusId == 2).Sum(x => x.Count), grouped.Where(x => x.StatusId == 3).Sum(x => x.Count), grouped.Where(x => x.StatusId == 4).Sum(x => x.Count));
    }

    private string CorrelationId()
    {
        var supplied = httpContextAccessor.HttpContext?.Request.Headers["X-Correlation-ID"].ToString();
        return Guid.TryParse(supplied, out var id) ? id.ToString("D") : Guid.NewGuid().ToString("D");
    }
}
