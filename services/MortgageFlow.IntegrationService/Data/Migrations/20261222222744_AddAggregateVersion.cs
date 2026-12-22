using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MortgageFlow.IntegrationService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAggregateVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "AggregateVersion",
                table: "IntegrationJobs",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LastSyncedVersion",
                table: "ExternalLoanMappings",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_IntegrationJobs_LoanId_AggregateVersion",
                table: "IntegrationJobs",
                columns: new[] { "LoanId", "AggregateVersion" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IntegrationJobs_LoanId_AggregateVersion",
                table: "IntegrationJobs");

            migrationBuilder.DropColumn(
                name: "AggregateVersion",
                table: "IntegrationJobs");

            migrationBuilder.DropColumn(
                name: "LastSyncedVersion",
                table: "ExternalLoanMappings");
        }
    }
}
