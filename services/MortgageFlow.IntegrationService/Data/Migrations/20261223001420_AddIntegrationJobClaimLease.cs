using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MortgageFlow.IntegrationService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIntegrationJobClaimLease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ClaimToken",
                table: "IntegrationJobs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LeaseExpiresAt",
                table: "IntegrationJobs",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_IntegrationJobs_Status_LeaseExpiresAt",
                table: "IntegrationJobs",
                columns: new[] { "Status", "LeaseExpiresAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IntegrationJobs_Status_LeaseExpiresAt",
                table: "IntegrationJobs");

            migrationBuilder.DropColumn(
                name: "ClaimToken",
                table: "IntegrationJobs");

            migrationBuilder.DropColumn(
                name: "LeaseExpiresAt",
                table: "IntegrationJobs");
        }
    }
}
