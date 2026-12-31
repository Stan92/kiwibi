using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderFunctions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Chaque groupe a sa carte dans la page d'un appareil. Sans groupe : ce qui touche à l'appareil lui-même.
            migrationBuilder.Sql("""
                UPDATE "Orders" SET "Group" = 'Messages' WHERE "Code" IN ('notify', 'drawing', 'ask');
                UPDATE "Orders" SET "Group" = 'Écran et son' WHERE "Code" IN ('brightness', 'standby', 'watch_face', 'show_page',
                    'flip_screen', 'idle_clock', 'auto_standby', 'screen_off', 'motion_wake', 'quotes', 'face_mood', 'volume', 'startup_sound');
                UPDATE "Orders" SET "Group" = 'Réveils' WHERE "Code" = 'alarm';
                UPDATE "Orders" SET "Group" = 'Lampes et prises' WHERE "Code" = 'switch';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
