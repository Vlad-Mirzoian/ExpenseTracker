using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpenseTracker.Data.Migrations
{
    /// <inheritdoc />
    public partial class MonobankClientId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ClientId",
                table: "MonobankConnections",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MonobankConnections_ClientId",
                table: "MonobankConnections",
                column: "ClientId",
                unique: true);

            // Read client-info again soon, which stores the id and finds accounts connected twice.
            migrationBuilder.Sql("UPDATE \"MonobankConnections\" SET \"LastClientInfoAt\" = NULL, \"IdleUntil\" = NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MonobankConnections_ClientId",
                table: "MonobankConnections");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "MonobankConnections");
        }
    }
}
