using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CentralVpnController.Infrastructure.Persistence.Migrations;

public partial class AddOutlineAccessKeyUsage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OutlineAccessKeyUsages",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "char(36) COLLATE ascii_general_ci", nullable: false),
                OutlineAccessKeyId = table.Column<Guid>(type: "char(36) COLLATE ascii_general_ci", nullable: false),
                BytesTransferred = table.Column<long>(type: "bigint", nullable: false),
                RecordedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutlineAccessKeyUsages", x => x.Id);
                table.ForeignKey("FK_OutlineAccessKeyUsages_OutlineAccessKeys_OutlineAccessKeyId", x => x.OutlineAccessKeyId,
                    "OutlineAccessKeys", "Id", onDelete: ReferentialAction.Cascade);
            });
        migrationBuilder.CreateIndex("IX_OutlineAccessKeyUsage_OutlineAccessKeyId_RecordedAt", "OutlineAccessKeyUsages",
            new[] { "OutlineAccessKeyId", "RecordedAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("OutlineAccessKeyUsages");
}
