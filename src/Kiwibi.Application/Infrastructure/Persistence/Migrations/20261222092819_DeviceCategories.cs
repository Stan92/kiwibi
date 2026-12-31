using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeviceCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "Devices",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            // Le type choisi devient une catégorie, avant de disparaître.
            migrationBuilder.Sql("""
                UPDATE "Devices" SET "Category" = CASE "Type"
                    WHEN 'companion' THEN 'display'
                    WHEN 'round_watch' THEN 'watch'
                    WHEN 'camera' THEN 'camera'
                END
                WHERE "Type" IS NOT NULL;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Devices_DeviceTypes_Type",
                table: "Devices");

            migrationBuilder.DropTable(
                name: "DeviceTypes");

            migrationBuilder.DropIndex(
                name: "IX_Devices_Type",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "Devices");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Category",
                table: "Devices");

            migrationBuilder.AddColumn<string>(
                name: "Type",
                table: "Devices",
                type: "character varying(40)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeviceTypes",
                columns: table => new
                {
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Orders = table.Column<string[]>(type: "text[]", nullable: false),
                    Signals = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeviceTypes", x => x.Code);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Devices_Type",
                table: "Devices",
                column: "Type");

            migrationBuilder.AddForeignKey(
                name: "FK_Devices_DeviceTypes_Type",
                table: "Devices",
                column: "Type",
                principalTable: "DeviceTypes",
                principalColumn: "Code",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
