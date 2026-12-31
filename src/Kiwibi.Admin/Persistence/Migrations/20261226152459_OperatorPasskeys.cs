using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Admin.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperatorPasskeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Identity 10 (schéma 3) annonce des longueurs pour quelques colonnes : elles restent en « text », comme dans Kiwibi.
            migrationBuilder.CreateTable(
                name: "OperatorPasskeys",
                schema: "admin",
                columns: table => new
                {
                    CredentialId = table.Column<byte[]>(type: "bytea", maxLength: 1024, nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastUsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Data = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OperatorPasskeys", x => x.CredentialId);
                    table.ForeignKey(
                        name: "FK_OperatorPasskeys_Operators_UserId",
                        column: x => x.UserId,
                        principalSchema: "admin",
                        principalTable: "Operators",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OperatorPasskeys_UserId",
                schema: "admin",
                table: "OperatorPasskeys",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OperatorPasskeys",
                schema: "admin");

        }
    }
}
