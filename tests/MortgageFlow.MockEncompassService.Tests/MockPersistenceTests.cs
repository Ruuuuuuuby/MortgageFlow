using Microsoft.Extensions.Configuration;
using MortgageFlow.MockEncompassService.Contracts;
using MortgageFlow.MockEncompassService.Services;

namespace MortgageFlow.MockEncompassService.Tests;

public sealed class MockPersistenceTests
{
    [Fact]
    public void Loan_borrower_document_and_idempotency_survive_state_recreation()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mortgageflow-mock-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "mock.db");
        var request = new ExternalLoanRequest("loan-42", "MF-FICTIONAL-42", "Casey Example", "casey@example.test", 300000m, 6m, 360, "1 Demo Way", "Pending", 2);
        string externalId;
        try
        {
            using (var state = NewState(path))
            {
                var created = state.CreateLoan(request, "event-stable-42");
                Assert.True(created.Created);
                externalId = created.Loan.ExternalLoanId;
                state.AddDocument(externalId, new DocumentMetadataRequest("income.pdf", "Income", 1024, "Synthetic metadata"));
            }
            using (var reopened = NewState(path))
            {
                Assert.NotNull(reopened.GetLoan(externalId));
                Assert.Equal("Casey", reopened.GetBorrower(externalId)?.FirstName);
                Assert.Single(reopened.GetDocuments(externalId));
                var duplicate = reopened.CreateLoan(request, "event-stable-42");
                Assert.False(duplicate.Created);
                Assert.Equal(externalId, duplicate.Loan.ExternalLoanId);
                var newer = reopened.CreateLoan(request with { AggregateVersion = 3, Principal = 310000m }, "event-stable-42");
                Assert.Equal(310000m, newer.Loan.Principal);
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Older_aggregate_update_cannot_replace_newer_external_state()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mortgageflow-mock-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using var state = NewState(Path.Combine(directory, "mock.db"));
            var request = new ExternalLoanRequest("loan-99", "MF-FICTIONAL-99", "Taylor Example", "taylor@example.test", 300000m, 6m, 360, "2 Demo Way", "Pending", 9);
            var loan = state.CreateLoan(request, "stable-key").Loan;
            var returned = state.UpdateLoan(loan.ExternalLoanId, request with { AggregateVersion = 8, Principal = 200000m });
            Assert.Equal(9, returned?.AggregateVersion);
            Assert.Equal(300000m, returned?.Principal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static MockExternalState NewState(string path) => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["MockState:DatabasePath"] = path }).Build());
}
