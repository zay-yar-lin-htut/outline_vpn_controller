using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CentralVpnController.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNormalizedServerUrl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NormalizedServerUrl",
                table: "OutlineServers",
                type: "varchar(700)",
                maxLength: 700,
                nullable: false,
                defaultValue: "")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_OutlineServers_NormalizedServerUrl",
                table: "OutlineServers",
                column: "NormalizedServerUrl",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OutlineServers_NormalizedServerUrl",
                table: "OutlineServers");

            migrationBuilder.DropColumn(
                name: "NormalizedServerUrl",
                table: "OutlineServers");
        }
    }
}
