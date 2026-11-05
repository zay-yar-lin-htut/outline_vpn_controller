using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CentralVpnController.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutlineAccessKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OutlineAccessKeys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    OutlineServerId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    OutlineAccessKeyId = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    AccessUrlEncrypted = table.Column<string>(type: "varchar(4096)", maxLength: 4096, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutlineAccessKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OutlineAccessKeys_OutlineServers_OutlineServerId",
                        column: x => x.OutlineServerId,
                        principalTable: "OutlineServers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_OutlineAccessKeys_OutlineServerId",
                table: "OutlineAccessKeys",
                column: "OutlineServerId");

            migrationBuilder.CreateIndex(
                name: "IX_OutlineAccessKeys_OutlineServerId_OutlineAccessKeyId",
                table: "OutlineAccessKeys",
                columns: new[] { "OutlineServerId", "OutlineAccessKeyId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OutlineAccessKeys");
        }
    }
}
