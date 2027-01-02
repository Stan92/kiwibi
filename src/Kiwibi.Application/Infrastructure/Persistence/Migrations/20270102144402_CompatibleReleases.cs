using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CompatibleReleases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompatibleReleases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false),
                    State = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    FoundAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ServedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ServedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Pinned = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompatibleReleases", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompatibleReleases_State",
                table: "CompatibleReleases",
                column: "State",
                unique: true,
                filter: "\"State\" <> 'Former'");

            // Écrites par l'administration ; Kiwibi les lit.
            migrationBuilder.Sql("""
                GRANT SELECT, INSERT, DELETE ON "CompatibleReleases" TO kiwibi_admin;
                GRANT UPDATE ("Content", "Count", "State", "ServedAt", "ServedBy", "Pinned") ON "CompatibleReleases" TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompatibleReleases");
        }
    }
}
