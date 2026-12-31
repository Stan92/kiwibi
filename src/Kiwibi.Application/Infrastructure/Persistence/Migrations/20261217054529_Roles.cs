using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Roles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlaceAccess",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlaceAccess", x => new { x.PlaceId, x.UserId });
                    table.ForeignKey(
                        name: "FK_PlaceAccess_Memberships_AccountId_UserId",
                        columns: x => new { x.AccountId, x.UserId },
                        principalTable: "Memberships",
                        principalColumns: new[] { "AccountId", "UserId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlaceAccess_Places_PlaceId",
                        column: x => x.PlaceId,
                        principalTable: "Places",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlaceAccess_AccountId_UserId",
                table: "PlaceAccess",
                columns: new[] { "AccountId", "UserId" });

            // L'ancien « Owner » est le seul rôle qui a existé jusqu'ici.
            migrationBuilder.Sql("""UPDATE "Memberships" SET "Role" = 'SuperAdministrator' WHERE "Role" = 'Owner'""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""UPDATE "Memberships" SET "Role" = 'Owner' WHERE "Role" = 'SuperAdministrator'""");
            migrationBuilder.DropTable(
                name: "PlaceAccess");
        }
    }
}
