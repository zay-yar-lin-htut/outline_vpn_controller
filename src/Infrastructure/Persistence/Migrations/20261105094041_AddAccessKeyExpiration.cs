using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CentralVpnController.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccessKeyExpiration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresAt",
                table: "OutlineAccessKeys",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutlineAccessKeys_IsActive_ExpiresAt",
                table: "OutlineAccessKeys",
                columns: new[] { "IsActive", "ExpiresAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OutlineAccessKeys_IsActive_ExpiresAt",
                table: "OutlineAccessKeys");

            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                table: "OutlineAccessKeys");
        }
    }
}
