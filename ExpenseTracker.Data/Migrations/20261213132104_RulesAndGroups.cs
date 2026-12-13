using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ExpenseTracker.Data.Migrations
{
    /// <inheritdoc />
    public partial class RulesAndGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Groups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    NameKey = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Keywords = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Groups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Groups_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GroupCategories",
                columns: table => new
                {
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupCategories", x => new { x.GroupId, x.CategoryId });
                    table.ForeignKey(
                        name: "FK_GroupCategories_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GroupCategories_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Custom categories become groups with the same ids, names and categories.
            migrationBuilder.Sql("""
                INSERT INTO "Groups" ("Id", "UserId", "Name", "NameKey", "Keywords")
                SELECT "Id", "UserId", "Name", lower("Name"), '{}' FROM "Categories" WHERE NOT "IsBuiltIn";
                INSERT INTO "GroupCategories" ("GroupId", "CategoryId")
                SELECT "CustomCategoryId", "BaseCategoryId" FROM "CategoryRelationships";
                DELETE FROM "Categories" WHERE NOT "IsBuiltIn";
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Categories_AspNetUsers_UserId",
                table: "Categories");

            migrationBuilder.DropTable(
                name: "CategoryRelationships");

            migrationBuilder.DropIndex(
                name: "IX_Categories_UserId_Name",
                table: "Categories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Categories_BuiltInHasNoOwner",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "IsBuiltIn",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "MccCodes",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "UserId",
                table: "Categories");

            migrationBuilder.AddColumn<Guid>(
                name: "CategoryRuleId",
                table: "Transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MerchantKey",
                table: "Transactions",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "Transactions",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "Categories",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CategorizedVersion",
                table: "AspNetUsers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RulesRevision",
                table: "AspNetUsers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "CategoryRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Match = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Pattern = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CategoryRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CategoryRules_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CategoryRules_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("1a12c08c-f9eb-4f29-8480-ef05137e0cf5"),
                columns: new[] { "Kind", "Name" },
                values: new object[] { 0, "Здоров’я" });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("2afd336a-03b8-4f17-8cfe-2c0e93cb4c49"),
                columns: new[] { "Kind", "Name" },
                values: new object[] { 1, "Перекази" });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("61e1f6c7-7b85-47d1-bb9a-d78f911e8cd3"),
                columns: new[] { "Kind", "Name" },
                values: new object[] { 0, "Авто й АЗС" });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("66666666-6666-6666-6666-666666666666"),
                column: "Kind",
                value: 3);

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("74d258ea-bf82-4934-bb9a-8a343d9da1ea"),
                columns: new[] { "Kind", "Name" },
                values: new object[] { 0, "Розваги" });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("86cdeb09-ae28-4a8f-9006-24ce4c44419f"),
                column: "Kind",
                value: 2);

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("a25a42f4-88b3-4006-b0c3-2c7a15a358e7"),
                column: "Kind",
                value: 0);

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("ad42b743-ef9a-43e5-b71f-97a742ae1a85"),
                columns: new[] { "Kind", "Name" },
                values: new object[] { 0, "Одяг і взуття" });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("b50ee9f0-3480-40d8-bb48-e15bf9e2fc03"),
                columns: new[] { "Kind", "Name" },
                values: new object[] { 0, "Доставка й пошта" });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("c1b15d7e-0b6f-4d19-9d8c-b0c8722277d0"),
                columns: new[] { "Kind", "Name" },
                values: new object[] { 0, "Кафе й ресторани" });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("cf668835-71a2-4868-87b8-3938ac9dabf9"),
                columns: new[] { "Kind", "Name" },
                values: new object[] { 0, "Комунальні послуги" });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("d177f3d7-d5d2-4d97-bd9e-45f54e2e268f"),
                columns: new[] { "Kind", "Name" },
                values: new object[] { 0, "Подорожі" });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("db60d0b9-89e6-4694-9295-56b688254a2f"),
                columns: new[] { "Kind", "Name" },
                values: new object[] { 1, "Готівка" });

            migrationBuilder.InsertData(
                table: "Categories",
                columns: new[] { "Id", "Kind", "Name" },
                values: new object[,]
                {
                    { new Guid("05464e6e-2106-4b02-a048-44ead1eaeb7d"), 0, "Електроніка й техніка" },
                    { new Guid("28013854-0d44-427e-af56-86f5a41ef320"), 0, "Тварини" },
                    { new Guid("36d49917-e8d7-4934-b455-b12f6b3ddaae"), 0, "Спорт" },
                    { new Guid("46246335-69eb-4145-8e5d-8bf3e90cb57b"), 0, "Транспорт" },
                    { new Guid("8092e270-9267-49f3-b4c4-a9b82dc6c1cf"), 0, "Освіта й книги" },
                    { new Guid("86c2508b-2696-4708-a215-47406cb8640d"), 0, "Зв’язок та інтернет" },
                    { new Guid("b645e6f8-ba8c-4569-9c4b-6f4133dc11eb"), 0, "Податки й держпослуги" },
                    { new Guid("c2116a58-47a0-44a0-9288-17cf9d84aec9"), 0, "Підписки й цифрові сервіси" },
                    { new Guid("f04a2993-3145-42b3-af0e-e35171722805"), 0, "Благодійність" },
                    { new Guid("f90937a8-e0ec-4f5b-860b-7f1f05e24ad7"), 0, "Краса й догляд" },
                    { new Guid("fe0ae721-0319-4681-b404-ed03f83ce548"), 0, "Дім і ремонт" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_CategoryRuleId",
                table: "Transactions",
                column: "CategoryRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_CategoryRules_CategoryId",
                table: "CategoryRules",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_CategoryRules_UserId_Match_Pattern",
                table: "CategoryRules",
                columns: new[] { "UserId", "Match", "Pattern" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupCategories_CategoryId",
                table: "GroupCategories",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Groups_UserId_NameKey",
                table: "Groups",
                columns: new[] { "UserId", "NameKey" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_CategoryRules_CategoryRuleId",
                table: "Transactions",
                column: "CategoryRuleId",
                principalTable: "CategoryRules",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_CategoryRules_CategoryRuleId",
                table: "Transactions");

            migrationBuilder.DropTable(
                name: "CategoryRules");

            migrationBuilder.DropTable(
                name: "GroupCategories");

            migrationBuilder.DropTable(
                name: "Groups");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_CategoryRuleId",
                table: "Transactions");

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("05464e6e-2106-4b02-a048-44ead1eaeb7d"));

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("28013854-0d44-427e-af56-86f5a41ef320"));

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("36d49917-e8d7-4934-b455-b12f6b3ddaae"));

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("46246335-69eb-4145-8e5d-8bf3e90cb57b"));

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("8092e270-9267-49f3-b4c4-a9b82dc6c1cf"));

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("86c2508b-2696-4708-a215-47406cb8640d"));

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("b645e6f8-ba8c-4569-9c4b-6f4133dc11eb"));

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("c2116a58-47a0-44a0-9288-17cf9d84aec9"));

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("f04a2993-3145-42b3-af0e-e35171722805"));

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("f90937a8-e0ec-4f5b-860b-7f1f05e24ad7"));

            migrationBuilder.DeleteData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("fe0ae721-0319-4681-b404-ed03f83ce548"));

            migrationBuilder.DropColumn(
                name: "CategoryRuleId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "MerchantKey",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "CategorizedVersion",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "RulesRevision",
                table: "AspNetUsers");

            migrationBuilder.AddColumn<bool>(
                name: "IsBuiltIn",
                table: "Categories",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int[]>(
                name: "MccCodes",
                table: "Categories",
                type: "integer[]",
                nullable: false,
                defaultValue: new int[0]);

            migrationBuilder.AddColumn<Guid>(
                name: "UserId",
                table: "Categories",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CategoryRelationships",
                columns: table => new
                {
                    CustomCategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    BaseCategoryId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CategoryRelationships", x => new { x.CustomCategoryId, x.BaseCategoryId });
                    table.ForeignKey(
                        name: "FK_CategoryRelationships_Categories_BaseCategoryId",
                        column: x => x.BaseCategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CategoryRelationships_Categories_CustomCategoryId",
                        column: x => x.CustomCategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("1a12c08c-f9eb-4f29-8480-ef05137e0cf5"),
                columns: new[] { "IsBuiltIn", "MccCodes", "Name", "UserId" },
                values: new object[] { true, new[] { 5912 }, "Аптеки", null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("2afd336a-03b8-4f17-8cfe-2c0e93cb4c49"),
                columns: new[] { "IsBuiltIn", "MccCodes", "Name", "UserId" },
                values: new object[] { true, new[] { 4829 }, "Зняття/Відправка", null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("61e1f6c7-7b85-47d1-bb9a-d78f911e8cd3"),
                columns: new[] { "IsBuiltIn", "MccCodes", "Name", "UserId" },
                values: new object[] { true, new[] { 5541 }, "АЗС", null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("66666666-6666-6666-6666-666666666666"),
                columns: new[] { "IsBuiltIn", "MccCodes", "UserId" },
                values: new object[] { true, new int[0], null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("74d258ea-bf82-4934-bb9a-8a343d9da1ea"),
                columns: new[] { "IsBuiltIn", "MccCodes", "Name", "UserId" },
                values: new object[] { true, new[] { 7832 }, "Кінотеатри", null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("86cdeb09-ae28-4a8f-9006-24ce4c44419f"),
                columns: new[] { "IsBuiltIn", "MccCodes", "UserId" },
                values: new object[] { true, new[] { 6012 }, null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("a25a42f4-88b3-4006-b0c3-2c7a15a358e7"),
                columns: new[] { "IsBuiltIn", "MccCodes", "UserId" },
                values: new object[] { true, new[] { 5411, 5499 }, null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("ad42b743-ef9a-43e5-b71f-97a742ae1a85"),
                columns: new[] { "IsBuiltIn", "MccCodes", "Name", "UserId" },
                values: new object[] { true, new[] { 5651 }, "Магазини одягу", null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("b50ee9f0-3480-40d8-bb48-e15bf9e2fc03"),
                columns: new[] { "IsBuiltIn", "MccCodes", "Name", "UserId" },
                values: new object[] { true, new[] { 5811, 8999 }, "Доставка", null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("c1b15d7e-0b6f-4d19-9d8c-b0c8722277d0"),
                columns: new[] { "IsBuiltIn", "MccCodes", "Name", "UserId" },
                values: new object[] { true, new[] { 5814, 5812, 5462 }, "Кафе/ресторани", null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("cf668835-71a2-4868-87b8-3938ac9dabf9"),
                columns: new[] { "IsBuiltIn", "MccCodes", "Name", "UserId" },
                values: new object[] { true, new[] { 4900 }, "Комуналка", null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("d177f3d7-d5d2-4d97-bd9e-45f54e2e268f"),
                columns: new[] { "IsBuiltIn", "MccCodes", "Name", "UserId" },
                values: new object[] { true, new[] { 7011 }, "Готелі", null });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "Id",
                keyValue: new Guid("db60d0b9-89e6-4694-9295-56b688254a2f"),
                columns: new[] { "IsBuiltIn", "MccCodes", "Name", "UserId" },
                values: new object[] { true, new[] { 6011 }, "Банки", null });

            migrationBuilder.CreateIndex(
                name: "IX_Categories_UserId_Name",
                table: "Categories",
                columns: new[] { "UserId", "Name" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Categories_BuiltInHasNoOwner",
                table: "Categories",
                sql: "\"IsBuiltIn\" = (\"UserId\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_CategoryRelationships_BaseCategoryId",
                table: "CategoryRelationships",
                column: "BaseCategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Categories_AspNetUsers_UserId",
                table: "Categories",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
