using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MortgageFlow.IntegrationService.Data;

public sealed class IntegrationDbContextFactory : IDesignTimeDbContextFactory<IntegrationDbContext>
{
    public IntegrationDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__IntegrationDb")
            ?? "Server=localhost,1433;Database=IntegrationDb;Integrated Security=True;TrustServerCertificate=True";
        return new IntegrationDbContext(new DbContextOptionsBuilder<IntegrationDbContext>().UseSqlServer(connection).Options);
    }
}
