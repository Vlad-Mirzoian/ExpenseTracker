using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpenseTracker.Data.Migrations
{
    /// <inheritdoc />
    public partial class MonobankSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Transactions imported before accounts existed belong to none. The background sync
            // loads them again together with the history; categories chosen by hand are lost.
            migrationBuilder.Sql("DELETE FROM \"Transactions\";");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_UserId_ExternalId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "LastSyncAttemptAt",
                table: "MonobankConnections");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WebhookAttemptAt",
                table: "MonobankConnections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AccountId",
                table: "Transactions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<decimal>(
                name: "Balance",
                table: "Transactions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "CashbackAmount",
                table: "Transactions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Comment",
                table: "Transactions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CounterName",
                table: "Transactions",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Hold",
                table: "Transactions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "OperationAmount",
                table: "Transactions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "OperationCurrencyCode",
                table: "Transactions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ClientName",
                table: "MonobankConnections",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastClientInfoAt",
                table: "MonobankConnections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                table: "MonobankConnections",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextRequestAt",
                table: "MonobankConnections",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RefreshRequestedAt",
                table: "MonobankConnections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "MonobankConnections",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "WebhookBaseUrl",
                table: "MonobankConnections",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WebhookSecretHash",
                table: "MonobankConnections",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BankAccounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    CurrencyCode = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IncludeInStats = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SyncedUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    BackfilledFrom = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    BackfillDone = table.Column<bool>(type: "boolean", nullable: false),
                    GapFrom = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    GapTo = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankAccounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BankAccounts_MonobankConnections_UserId",
                        column: x => x.UserId,
                        principalTable: "MonobankConnections",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MonobankWebhookEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonobankWebhookEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MonobankWebhookEvents_MonobankConnections_UserId",
                        column: x => x.UserId,
                        principalTable: "MonobankConnections",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_AccountId_ExternalId",
                table: "Transactions",
                columns: new[] { "AccountId", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MonobankConnections_Status_NextRequestAt",
                table: "MonobankConnections",
                columns: new[] { "Status", "NextRequestAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MonobankConnections_WebhookSecretHash",
                table: "MonobankConnections",
                column: "WebhookSecretHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BankAccounts_UserId_ExternalId",
                table: "BankAccounts",
                columns: new[] { "UserId", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MonobankWebhookEvents_ReceivedAt",
                table: "MonobankWebhookEvents",
                column: "ReceivedAt",
                filter: "\"ProcessedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MonobankWebhookEvents_UserId",
                table: "MonobankWebhookEvents",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_BankAccounts_AccountId",
                table: "Transactions",
                column: "AccountId",
                principalTable: "BankAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_BankAccounts_AccountId",
                table: "Transactions");

            migrationBuilder.DropTable(
                name: "BankAccounts");

            migrationBuilder.DropTable(
                name: "MonobankWebhookEvents");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_AccountId_ExternalId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_MonobankConnections_Status_NextRequestAt",
                table: "MonobankConnections");

            migrationBuilder.DropIndex(
                name: "IX_MonobankConnections_WebhookSecretHash",
                table: "MonobankConnections");

            migrationBuilder.DropColumn(
                name: "AccountId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "Balance",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "CashbackAmount",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "Comment",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "CounterName",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "Hold",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "OperationAmount",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "OperationCurrencyCode",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ClientName",
                table: "MonobankConnections");

            migrationBuilder.DropColumn(
                name: "LastClientInfoAt",
                table: "MonobankConnections");

            migrationBuilder.DropColumn(
                name: "LastError",
                table: "MonobankConnections");

            migrationBuilder.DropColumn(
                name: "NextRequestAt",
                table: "MonobankConnections");

            migrationBuilder.DropColumn(
                name: "RefreshRequestedAt",
                table: "MonobankConnections");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "MonobankConnections");

            migrationBuilder.DropColumn(
                name: "WebhookBaseUrl",
                table: "MonobankConnections");

            migrationBuilder.DropColumn(
                name: "WebhookSecretHash",
                table: "MonobankConnections");

            migrationBuilder.DropColumn(
                name: "WebhookAttemptAt",
                table: "MonobankConnections");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastSyncAttemptAt",
                table: "MonobankConnections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_UserId_ExternalId",
                table: "Transactions",
                columns: new[] { "UserId", "ExternalId" },
                unique: true);
        }
    }
}
