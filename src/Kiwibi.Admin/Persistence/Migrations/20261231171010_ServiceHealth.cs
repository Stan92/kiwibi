using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Admin.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ServiceHealth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DiskDays",
                schema: "admin",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Free = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiskDays", x => x.Day);
                });

            migrationBuilder.CreateTable(
                name: "ServiceIncidents",
                schema: "admin",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Subject = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ToldAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceIncidents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ServicesSeen",
                schema: "admin",
                columns: table => new
                {
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServicesSeen", x => x.Name);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceIncidents_Subject",
                schema: "admin",
                table: "ServiceIncidents",
                column: "Subject",
                unique: true,
                filter: "\"EndedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DiskDays",
                schema: "admin");

            migrationBuilder.DropTable(
                name: "ServiceIncidents",
                schema: "admin");

            migrationBuilder.DropTable(
                name: "ServicesSeen",
                schema: "admin");
        }
    }
}
