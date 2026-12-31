using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class QuestionSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "UnansweredQuestions",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Kiwibi");

            // L'assistant de l'administration y note aussi les siennes : il ajoute, il n'efface rien.
            migrationBuilder.Sql("""
                ALTER TABLE "UnansweredQuestions" ALTER COLUMN "Source" DROP DEFAULT;
                GRANT INSERT ("Id", "At", "Topic", "Need", "Language", "Source", "HandledAt") ON "UnansweredQuestions" TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""REVOKE INSERT ON "UnansweredQuestions" FROM kiwibi_admin;""");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "UnansweredQuestions");
        }
    }
}
