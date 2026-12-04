using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BakkahHolding.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LeadMergedIntoIndexNonUnique : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Leads_MergedIntoLeadId",
                table: "Leads");

            migrationBuilder.CreateIndex(
                name: "IX_Leads_MergedIntoLeadId",
                table: "Leads",
                column: "MergedIntoLeadId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Leads_MergedIntoLeadId",
                table: "Leads");

            migrationBuilder.CreateIndex(
                name: "IX_Leads_MergedIntoLeadId",
                table: "Leads",
                column: "MergedIntoLeadId",
                unique: true,
                filter: "[MergedIntoLeadId] IS NOT NULL");
        }
    }
}
