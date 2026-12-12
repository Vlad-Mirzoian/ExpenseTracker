using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpenseTracker.Data.Migrations
{
    /// <inheritdoc />
    public partial class OwnTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CounterIban",
                table: "Transactions",
                type: "character varying(34)",
                maxLength: 34,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Iban",
                table: "BankAccounts",
                type: "character varying(34)",
                maxLength: 34,
                nullable: true);

            // The saved accounts and operations have no IBANs yet: read the accounts again and
            // load the statements anew. Known operations are updated in place, so categories
            // chosen by hand stay.
            migrationBuilder.Sql("UPDATE \"BankAccounts\" SET \"SyncedUntil\" = NULL, \"BackfilledFrom\" = NULL, \"BackfillDone\" = FALSE, \"GapFrom\" = NULL, \"GapTo\" = NULL;");
            migrationBuilder.Sql("UPDATE \"MonobankConnections\" SET \"LastClientInfoAt\" = NULL, \"IdleUntil\" = NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CounterIban",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "Iban",
                table: "BankAccounts");
        }
    }
}
