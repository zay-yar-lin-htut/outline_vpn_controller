using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CentralVpnController.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserAccessKeyMapping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "UserId",
                table: "OutlineAccessKeys",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.CreateIndex(
                name: "IX_OutlineAccessKeys_UserId",
                table: "OutlineAccessKeys",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_OutlineAccessKeys_Users_UserId",
                table: "OutlineAccessKeys",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OutlineAccessKeys_Users_UserId",
                table: "OutlineAccessKeys");

            migrationBuilder.DropIndex(
                name: "IX_OutlineAccessKeys_UserId",
                table: "OutlineAccessKeys");

            migrationBuilder.DropColumn(
                name: "UserId",
                table: "OutlineAccessKeys");
        }
    }
}
