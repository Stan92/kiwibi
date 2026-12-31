using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NeutralSwitchName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Un nom changé dans l'administration reste tel quel.
            migrationBuilder.Sql("""
                UPDATE "CatalogNames" SET "Text" = 'On or off' WHERE "Key" = 'order:switch' AND "Language" = 'en' AND "Text" = 'Lamp or plug';
                UPDATE "Orders" SET "Name" = 'Marche ou arrêt' WHERE "Code" = 'switch' AND "Name" = 'Lampe ou prise';
                UPDATE "CatalogNames" SET "Key" = 'group:Marche et arrêt', "Text" = 'On and off' WHERE "Key" = 'group:Lampes et prises' AND "Language" = 'en' AND "Text" = 'Lamps and plugs';
                UPDATE "Orders" SET "Group" = 'Marche et arrêt' WHERE "Code" = 'switch' AND "Group" = 'Lampes et prises';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Un nom changé dans l'administration reste tel quel.
            migrationBuilder.Sql("""
                UPDATE "CatalogNames" SET "Text" = 'Lamp or plug' WHERE "Key" = 'order:switch' AND "Language" = 'en' AND "Text" = 'On or off';
                UPDATE "Orders" SET "Name" = 'Lampe ou prise' WHERE "Code" = 'switch' AND "Name" = 'Marche ou arrêt';
                UPDATE "CatalogNames" SET "Key" = 'group:Lampes et prises', "Text" = 'Lamps and plugs' WHERE "Key" = 'group:Marche et arrêt' AND "Language" = 'en' AND "Text" = 'On and off';
                UPDATE "Orders" SET "Group" = 'Lampes et prises' WHERE "Code" = 'switch' AND "Group" = 'Marche et arrêt';
                """);
        }
    }
}
