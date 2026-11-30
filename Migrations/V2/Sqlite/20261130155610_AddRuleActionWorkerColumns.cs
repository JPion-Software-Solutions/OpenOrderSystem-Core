using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpenOrderSystem.Core.Migrations.V2.Sqlite
{
    /// <inheritdoc />
    public partial class AddRuleActionWorkerColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ErrorType",
                table: "QueuedRuleActions",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "JobId",
                table: "QueuedRuleActions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "NextAttemptAt",
                table: "QueuedRuleActions",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ErrorType",
                table: "QueuedRuleActions");

            migrationBuilder.DropColumn(
                name: "JobId",
                table: "QueuedRuleActions");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                table: "QueuedRuleActions");
        }
    }
}
