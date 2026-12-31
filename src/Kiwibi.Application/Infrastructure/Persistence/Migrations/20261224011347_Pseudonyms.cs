using Kiwibi.Application.Domain;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Pseudonyms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Pseudonym",
                table: "AspNetUsers",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql(PseudonymStamp.FillSql("\"AspNetUsers\"", Kiwibi.Core.Ai.Pseudonyms.Person));

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_Pseudonym",
                table: "AspNetUsers",
                column: "Pseudonym",
                unique: true);

            // Pour l'assistant de l'administration : une colonne de plus, à la fin.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW support."Members" AS
                SELECT m."AccountId", u."Id" AS "UserId", u."DisplayName", u."Email", m."Role",
                    u."TwoFactorEnabled", u."PasswordHash" IS NULL AS "Invited", u."EmailConfirmed",
                    u."CreatedAt", u."FirstSignInAt", u."LastSignInAt", u."Pseudonym"
                FROM "Memberships" m JOIN "AspNetUsers" u ON u."Id" = m."UserId";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP VIEW support."Members";
                CREATE VIEW support."Members" AS
                SELECT m."AccountId", u."Id" AS "UserId", u."DisplayName", u."Email", m."Role",
                    u."TwoFactorEnabled", u."PasswordHash" IS NULL AS "Invited", u."EmailConfirmed",
                    u."CreatedAt", u."FirstSignInAt", u."LastSignInAt"
                FROM "Memberships" m JOIN "AspNetUsers" u ON u."Id" = m."UserId";
                GRANT SELECT ON support."Members" TO kiwibi_admin;
                """);

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_Pseudonym",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "Pseudonym",
                table: "AspNetUsers");
        }
    }
}
