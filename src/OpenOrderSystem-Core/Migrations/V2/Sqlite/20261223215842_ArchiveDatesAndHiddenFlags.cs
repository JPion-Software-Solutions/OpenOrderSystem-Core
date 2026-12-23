using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpenOrderSystem.Core.Migrations.V2.Sqlite
{
    /// <inheritdoc />
    public partial class ArchiveDatesAndHiddenFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ArchivedUtc",
                table: "Variants",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Flags",
                table: "Variants",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "ArchivedUtc",
                table: "Products",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ArchivedUtc",
                table: "ProductGroups",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Flags",
                table: "ProductGroups",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "ArchivedUtc",
                table: "Options",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Product_ArchivedUtc",
                table: "Products",
                column: "ArchivedUtc");

            // The date an already archived product was archived was never recorded, so it gets the migration's.
            // SQLite stores a DateTimeOffset as DateTimeOffsetToBinaryConverter does: ticks / 1000, shifted left 11 bits,
            // plus the offset in minutes (0 for UTC).
            migrationBuilder.Sql(
                """
                UPDATE "Products" SET "ArchivedUtc" = (((CAST(strftime('%s', 'now') AS INTEGER) + 62135596800) * 10000) << 11) WHERE "IsArchived" = 1;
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
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql(
                """
                UPDATE "Products" SET "IsArchived" = 1 WHERE "ArchivedUtc" IS NOT NULL;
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
