using Kiwibi.Application.Domain;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Admin.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperatorPseudonyms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Pseudonym",
                schema: "admin",
                table: "Operators",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql(PseudonymStamp.FillSql("admin.\"Operators\"", Kiwibi.Core.Ai.Pseudonyms.Collaborator));

            migrationBuilder.CreateIndex(
                name: "IX_Operators_Pseudonym",
                schema: "admin",
                table: "Operators",
                column: "Pseudonym",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Operators_Pseudonym",
                schema: "admin",
                table: "Operators");

            migrationBuilder.DropColumn(
                name: "Pseudonym",
                schema: "admin",
                table: "Operators");
        }
    }
}
