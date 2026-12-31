using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssistanceRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OperatorName",
                table: "SupportRequests",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            // L'administration écrit le prénom de qui demande un accès d'assistance.
            migrationBuilder.Sql("""GRANT INSERT ("OperatorName") ON "SupportRequests" TO kiwibi_admin;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""REVOKE INSERT ("OperatorName") ON "SupportRequests" FROM kiwibi_admin;""");
            migrationBuilder.DropColumn(
                name: "OperatorName",
                table: "SupportRequests");
        }
    }
}
