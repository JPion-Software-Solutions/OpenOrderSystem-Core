using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpenOrderSystem.Core.Migrations.V2.Sqlite
{
    /// <inheritdoc />
    public partial class StatusDatesAndTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "HiddenUntil",
                table: "Variants",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "InternalUntil",
                table: "Variants",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "OutOfStockUntil",
                table: "Variants",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HiddenUntil",
                table: "Products",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "InternalUntil",
                table: "Products",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "OutOfStockUntil",
                table: "Products",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HiddenUntil",
                table: "ProductGroups",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "InternalUntil",
                table: "ProductGroups",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HiddenUntil",
                table: "Options",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "InternalUntil",
                table: "Options",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "OutOfStockUntil",
                table: "Options",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowInternalItems",
                table: "Carts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "OptionTags",
                columns: table => new
                {
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Key = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ValueJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OptionTags", x => new { x.ItemId, x.Key });
                    table.ForeignKey(
                        name: "FK_OptionTags_Options_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Options",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProductTags",
                columns: table => new
                {
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Key = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ValueJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductTags", x => new { x.ItemId, x.Key });
                    table.ForeignKey(
                        name: "FK_ProductTags_Products_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VariantTags",
                columns: table => new
                {
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Key = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ValueJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VariantTags", x => new { x.ItemId, x.Key });
                    table.ForeignKey(
                        name: "FK_VariantTags_Variants_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Variants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OptionTags_Key",
                table: "OptionTags",
                column: "Key");

            migrationBuilder.CreateIndex(
                name: "IX_ProductTags_Key",
                table: "ProductTags",
                column: "Key");

            migrationBuilder.CreateIndex(
                name: "IX_VariantTags_Key",
                table: "VariantTags",
                column: "Key");

            // The old flags become dates with no end, and highlighted and promoted become tags. A disabled option was
            // retired, which is now what archiving means. The Custom and Addon flags were never used, so they are dropped.
            migrationBuilder.Sql(
                """
                UPDATE "Products" SET "HiddenUntil" = (((253402214400 + 62135596800) * 10000) << 11) WHERE ("Flags" & 2) <> 0;
                UPDATE "Variants" SET "HiddenUntil" = (((253402214400 + 62135596800) * 10000) << 11) WHERE ("Flags" & 1) <> 0;
                UPDATE "ProductGroups" SET "HiddenUntil" = (((253402214400 + 62135596800) * 10000) << 11) WHERE ("Flags" & 1) <> 0;
                UPDATE "Options" SET "HiddenUntil" = (((253402214400 + 62135596800) * 10000) << 11) WHERE ("Flags" & 2) <> 0;
                UPDATE "Products" SET "OutOfStockUntil" = (((253402214400 + 62135596800) * 10000) << 11) WHERE ("Flags" & 1) <> 0;
                UPDATE "Options" SET "OutOfStockUntil" = (((253402214400 + 62135596800) * 10000) << 11) WHERE ("Flags" & 1) <> 0;
                UPDATE "Options" SET "ArchivedUtc" = (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) WHERE ("Flags" & 4) <> 0 AND "ArchivedUtc" IS NULL;
                INSERT INTO "ProductTags" ("ItemId", "Key") SELECT "Id", 'core.highlighted' FROM "Products" WHERE ("Flags" & 4) <> 0;
                INSERT INTO "ProductTags" ("ItemId", "Key") SELECT "Id", 'core.on_special' FROM "Products" WHERE ("Flags" & 8) <> 0;
                """);

            migrationBuilder.DropColumn(
                name: "Flags",
                table: "Variants");

            migrationBuilder.DropColumn(
                name: "Flags",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "Flags",
                table: "ProductGroups");

            migrationBuilder.DropColumn(
                name: "Flags",
                table: "Options");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Flags",
                table: "Variants",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Flags",
                table: "Products",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Flags",
                table: "ProductGroups",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Flags",
                table: "Options",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            // Internal-only items go back to hidden, since the old version would show them to customers.
            migrationBuilder.Sql(
                """
                UPDATE "Products" SET "Flags" = (CASE WHEN "OutOfStockUntil" > (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) THEN 1 ELSE 0 END)
                    + (CASE WHEN "HiddenUntil" > (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) OR "InternalUntil" > (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) THEN 2 ELSE 0 END)
                    + (CASE WHEN EXISTS (SELECT 1 FROM "ProductTags" WHERE "ProductTags"."ItemId" = "Products"."Id" AND "ProductTags"."Key" = 'core.highlighted') THEN 4 ELSE 0 END)
                    + (CASE WHEN EXISTS (SELECT 1 FROM "ProductTags" WHERE "ProductTags"."ItemId" = "Products"."Id" AND "ProductTags"."Key" = 'core.on_special') THEN 8 ELSE 0 END);
                UPDATE "Options" SET "Flags" = (CASE WHEN "OutOfStockUntil" > (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) THEN 1 ELSE 0 END) + (CASE WHEN "HiddenUntil" > (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) OR "InternalUntil" > (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) THEN 2 ELSE 0 END);
                UPDATE "Variants" SET "Flags" = (CASE WHEN "HiddenUntil" > (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) OR "InternalUntil" > (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) THEN 1 ELSE 0 END);
                UPDATE "ProductGroups" SET "Flags" = (CASE WHEN "HiddenUntil" > (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) OR "InternalUntil" > (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) THEN 1 ELSE 0 END);
                """);

            migrationBuilder.DropTable(
                name: "OptionTags");

            migrationBuilder.DropTable(
                name: "ProductTags");

            migrationBuilder.DropTable(
                name: "VariantTags");

            migrationBuilder.DropColumn(
                name: "HiddenUntil",
                table: "Variants");

            migrationBuilder.DropColumn(
                name: "InternalUntil",
                table: "Variants");

            migrationBuilder.DropColumn(
                name: "OutOfStockUntil",
                table: "Variants");

            migrationBuilder.DropColumn(
                name: "HiddenUntil",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "InternalUntil",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "OutOfStockUntil",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "HiddenUntil",
                table: "ProductGroups");

            migrationBuilder.DropColumn(
                name: "InternalUntil",
                table: "ProductGroups");

            migrationBuilder.DropColumn(
                name: "HiddenUntil",
                table: "Options");

            migrationBuilder.DropColumn(
                name: "InternalUntil",
                table: "Options");

            migrationBuilder.DropColumn(
                name: "OutOfStockUntil",
                table: "Options");

            migrationBuilder.DropColumn(
                name: "AllowInternalItems",
                table: "Carts");
        }
    }
}
