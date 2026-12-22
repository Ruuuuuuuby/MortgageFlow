using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MortgageFlow.LoanService.Data;

public sealed class LoanDbContextFactory : IDesignTimeDbContextFactory<LoanDbContext>
{
    public LoanDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__LoanDb")
            ?? "Server=localhost,1433;Database=LoanDb;Integrated Security=True;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<LoanDbContext>().UseSqlServer(connection).Options;
        return new LoanDbContext(options);
    }
}
