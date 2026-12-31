using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WelcomeHelp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WelcomeHelpSentAt",
                table: "Accounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "WelcomeSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    HelpAfterDays = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WelcomeSettings", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "WelcomeSettings",
                columns: new[] { "Id", "HelpAfterDays" },
                values: new object[] { 1, 3 });

            // Les comptes d'avant ne reçoivent rien : sinon tous ceux sans carte recevraient l'e-mail à la mise en ligne.
            // L'administration lit le délai et le change ; elle ne touche à rien d'autre.
            migrationBuilder.Sql("""
                UPDATE "Accounts" SET "WelcomeHelpSentAt" = now();
                GRANT SELECT ON "WelcomeSettings" TO kiwibi_admin;
                GRANT UPDATE ("HelpAfterDays") ON "WelcomeSettings" TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WelcomeSettings");

            migrationBuilder.DropColumn(
                name: "WelcomeHelpSentAt",
                table: "Accounts");
        }
    }
}
