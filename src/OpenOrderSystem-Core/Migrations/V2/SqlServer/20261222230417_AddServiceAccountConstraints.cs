using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpenOrderSystem.Core.Migrations.V2.SqlServer
{
    /// <inheritdoc />
    public partial class AddServiceAccountConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_User_KeyIsService",
                table: "AspNetUsers",
                sql: "\"ApiKeyId\" IS NULL OR (\"Flags\" & 1) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_User_ServiceNoPassword",
                table: "AspNetUsers",
                sql: "\"PasswordHash\" IS NULL OR (\"Flags\" & 1) = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_User_KeyIsService",
                table: "AspNetUsers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_User_ServiceNoPassword",
                table: "AspNetUsers");
        }
    }
}
