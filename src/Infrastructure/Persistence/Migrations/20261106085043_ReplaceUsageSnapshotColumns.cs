using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CentralVpnController.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReplaceUsageSnapshotColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OutlineAccessKeyUsage_OutlineAccessKeyId_RecordedAt",
                table: "OutlineAccessKeyUsages");

            migrationBuilder.DropColumn(
                name: "RecordedAt",
                table: "OutlineAccessKeyUsages");

            migrationBuilder.RenameColumn(
                name: "BytesTransferred",
                table: "OutlineAccessKeyUsages",
                newName: "TotalBytesTransferred");

            migrationBuilder.AddColumn<long>(
                name: "TodayBytesTransferred",
                table: "OutlineAccessKeyUsages",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "TodayUsage",
                table: "OutlineAccessKeyUsages",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.Sql(
                "UPDATE `OutlineAccessKeyUsages` SET `TodayBytesTransferred` = `TotalBytesTransferred`, `TodayUsage` = 0;");

            migrationBuilder.CreateIndex(
                name: "IX_OutlineAccessKeyUsage_OutlineAccessKeyId",
                table: "OutlineAccessKeyUsages",
                column: "OutlineAccessKeyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OutlineAccessKeyUsage_OutlineAccessKeyId",
                table: "OutlineAccessKeyUsages");

            migrationBuilder.DropColumn(
                name: "TodayBytesTransferred",
                table: "OutlineAccessKeyUsages");

            migrationBuilder.DropColumn(
                name: "TodayUsage",
                table: "OutlineAccessKeyUsages");

            migrationBuilder.RenameColumn(
                name: "TotalBytesTransferred",
                table: "OutlineAccessKeyUsages",
                newName: "BytesTransferred");

            migrationBuilder.AddColumn<DateTime>(
                name: "RecordedAt",
                table: "OutlineAccessKeyUsages",
                type: "datetime(6)",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.CreateIndex(
                name: "IX_OutlineAccessKeyUsage_OutlineAccessKeyId_RecordedAt",
                table: "OutlineAccessKeyUsages",
                columns: new[] { "OutlineAccessKeyId", "RecordedAt" });
        }
    }
}
