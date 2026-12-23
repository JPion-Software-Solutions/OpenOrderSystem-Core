using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpenOrderSystem.Core.Migrations.V2.Npgsql
{
    /// <inheritdoc />
    public partial class ArchiveDatesAndHiddenFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ArchivedUtc",
                table: "Variants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Flags",
                table: "Variants",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ArchivedUtc",
                table: "Products",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ArchivedUtc",
                table: "ProductGroups",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Flags",
                table: "ProductGroups",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ArchivedUtc",
                table: "Options",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Product_ArchivedUtc",
                table: "Products",
                column: "ArchivedUtc");

            // The date an already archived product was archived was never recorded, so it gets the migration's.
            migrationBuilder.Sql(
                """
                UPDATE "Products" SET "ArchivedUtc" = now() WHERE "IsArchived" = TRUE;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Product_IsArchived",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "Products");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "Products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql(
                """
                UPDATE "Products" SET "IsArchived" = TRUE WHERE "ArchivedUtc" IS NOT NULL;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Product_ArchivedUtc",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "ArchivedUtc",
                table: "Variants");

            migrationBuilder.DropColumn(
                name: "Flags",
                table: "Variants");

            migrationBuilder.DropColumn(
                name: "ArchivedUtc",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "ArchivedUtc",
                table: "ProductGroups");

            migrationBuilder.DropColumn(
                name: "Flags",
                table: "ProductGroups");

            migrationBuilder.DropColumn(
                name: "ArchivedUtc",
                table: "Options");

            migrationBuilder.CreateIndex(
                name: "IX_Product_IsArchived",
                table: "Products",
                column: "IsArchived");
        }
    }
}
