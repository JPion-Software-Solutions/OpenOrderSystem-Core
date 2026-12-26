using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpenOrderSystem.Core.Migrations.V2.SqlServer
{
    /// <inheritdoc />
    public partial class RenameStatusDatesToUtc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "OutOfStockUntil",
                table: "Variants",
                newName: "OutOfStockUntilUtc");

            migrationBuilder.RenameColumn(
                name: "InternalUntil",
                table: "Variants",
                newName: "InternalUntilUtc");

            migrationBuilder.RenameColumn(
                name: "HiddenUntil",
                table: "Variants",
                newName: "HiddenUntilUtc");

            migrationBuilder.RenameColumn(
                name: "OutOfStockUntil",
                table: "Products",
                newName: "OutOfStockUntilUtc");

            migrationBuilder.RenameColumn(
                name: "InternalUntil",
                table: "Products",
                newName: "InternalUntilUtc");

            migrationBuilder.RenameColumn(
                name: "HiddenUntil",
                table: "Products",
                newName: "HiddenUntilUtc");

            migrationBuilder.RenameColumn(
                name: "InternalUntil",
                table: "ProductGroups",
                newName: "InternalUntilUtc");

            migrationBuilder.RenameColumn(
                name: "HiddenUntil",
                table: "ProductGroups",
                newName: "HiddenUntilUtc");

            migrationBuilder.RenameColumn(
                name: "OutOfStockUntil",
                table: "Options",
                newName: "OutOfStockUntilUtc");

            migrationBuilder.RenameColumn(
                name: "InternalUntil",
                table: "Options",
                newName: "InternalUntilUtc");

            migrationBuilder.RenameColumn(
                name: "HiddenUntil",
                table: "Options",
                newName: "HiddenUntilUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "OutOfStockUntilUtc",
                table: "Variants",
                newName: "OutOfStockUntil");

            migrationBuilder.RenameColumn(
                name: "InternalUntilUtc",
                table: "Variants",
                newName: "InternalUntil");

            migrationBuilder.RenameColumn(
                name: "HiddenUntilUtc",
                table: "Variants",
                newName: "HiddenUntil");

            migrationBuilder.RenameColumn(
                name: "OutOfStockUntilUtc",
                table: "Products",
                newName: "OutOfStockUntil");

            migrationBuilder.RenameColumn(
                name: "InternalUntilUtc",
                table: "Products",
                newName: "InternalUntil");

            migrationBuilder.RenameColumn(
                name: "HiddenUntilUtc",
                table: "Products",
                newName: "HiddenUntil");

            migrationBuilder.RenameColumn(
                name: "InternalUntilUtc",
                table: "ProductGroups",
                newName: "InternalUntil");

            migrationBuilder.RenameColumn(
                name: "HiddenUntilUtc",
                table: "ProductGroups",
                newName: "HiddenUntil");

            migrationBuilder.RenameColumn(
                name: "OutOfStockUntilUtc",
                table: "Options",
                newName: "OutOfStockUntil");

            migrationBuilder.RenameColumn(
                name: "InternalUntilUtc",
                table: "Options",
                newName: "InternalUntil");

            migrationBuilder.RenameColumn(
                name: "HiddenUntilUtc",
                table: "Options",
                newName: "HiddenUntil");
        }
    }
}
