using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CentralVpnController.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutlineCertificateSha256 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CertificateSha256",
                table: "OutlineServers",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CertificateSha256",
                table: "OutlineServers");
        }
    }
}
