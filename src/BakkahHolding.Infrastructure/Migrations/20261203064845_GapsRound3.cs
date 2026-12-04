using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BakkahHolding.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GapsRound3 : Migration
    {
        /// <inheritdoc />
                protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"CREATE TRIGGER [dbo].[TR_PaymentLedgerEntries_AppendOnly] ON [dbo].[PaymentLedgerEntries]
INSTEAD OF UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    THROW 51000, 'PaymentLedgerEntries is append-only: UPDATE and DELETE are not allowed.', 1;
END");
            migrationBuilder.Sql(@"CREATE TRIGGER [dbo].[TR_AuditLogs_AppendOnly] ON [dbo].[AuditLogs]
INSTEAD OF UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    THROW 51001, 'AuditLogs is insert-only: UPDATE and DELETE are not allowed.', 1;
END");
        }

        /// <inheritdoc />
                protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_PaymentLedgerEntries_AppendOnly]");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_AuditLogs_AppendOnly]");
        }
    }
}
