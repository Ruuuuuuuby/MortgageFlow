using MortgageFlow.LoanService.Contracts;

namespace MortgageFlow.LoanService.Services;

public interface ILoanService
{
    Task<LoanResponse> CreateAsync(CreateLoanRequest request, CancellationToken cancellationToken);
    Task<LoanListResponse> ListAsync(string? search, int? statusId, int page, int pageSize, CancellationToken cancellationToken);
    Task<LoanResponse?> GetAsync(int id, CancellationToken cancellationToken);
    Task<LoanResponse?> UpdateAsync(int id, UpdateLoanRequest request, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken);
    Task<IReadOnlyList<AuditLogResponse>?> GetAuditAsync(int id, CancellationToken cancellationToken);
    Task<LoanStatisticsResponse> GetStatisticsAsync(CancellationToken cancellationToken);
}
