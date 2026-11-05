using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CentralVpnController.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccessKeyDataLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "DataLimitBytes",
                table: "OutlineAccessKeys",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DataLimitBytes",
                table: "OutlineAccessKeys");
        }
    }
}
