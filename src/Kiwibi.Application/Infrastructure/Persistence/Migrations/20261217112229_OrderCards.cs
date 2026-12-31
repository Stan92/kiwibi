using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderCards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // « Message » et « Dessin » sont les onglets d'une même carte ; la question a la sienne.
            migrationBuilder.Sql("""
                UPDATE "Orders" SET "Name" = 'Message' WHERE "Code" = 'notify';
                UPDATE "Orders" SET "Name" = 'Dessin' WHERE "Code" = 'drawing';
                UPDATE "Orders" SET "Group" = 'Poser une question' WHERE "Code" = 'ask';
                UPDATE "Orders" SET "Group" = 'Réglages' WHERE "Group" = 'Écran et son' OR "Code" IN ('greetings', 'night', 'board_name');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
