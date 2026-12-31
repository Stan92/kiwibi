using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SandboxLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SandboxLimits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    MaxSpaces = table.Column<int>(type: "integer", nullable: false),
                    QuestionsPerSpace = table.Column<int>(type: "integer", nullable: false),
                    MonthlyQuestions = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SandboxLimits", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "SandboxLimits",
                columns: new[] { "Id", "MaxSpaces", "MonthlyQuestions", "QuestionsPerSpace" },
                values: new object[] { 1, 10, 1000, 20 });

            // L'administration lit les limites et ne change que leurs valeurs.
            migrationBuilder.Sql("""
                GRANT SELECT ON "SandboxLimits" TO kiwibi_admin;
                GRANT UPDATE ("MaxSpaces", "QuestionsPerSpace", "MonthlyQuestions") ON "SandboxLimits" TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SandboxLimits");
        }
    }
}
