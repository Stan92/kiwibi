using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeviceHardware : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Hardware",
                table: "Devices",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Sensors",
                table: "Devices",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            // Montrés par l'administration seulement. Pas les éléments eux-mêmes : leur nom dit quelque chose de la maison.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW support."Devices" AS
                SELECT d."Id", d."AccountId", d."PlaceId", d."Contract" ->> 'model' AS "Model", d."Contract" ->> 'maker' AS "Maker",
                    COALESCE(d."Contract" ->> 'category', d."Category") AS "Category", d."Version", d."Sdk",
                    d."Online", d."ProtectedSecret" IS NOT NULL AS "Linked", d."CreatedAt", d."FirstSeenAt", d."LastSeenAt",
                    d."Hardware", d."Sensors"
                FROM "Devices" d
                WHERE d."DeletedAt" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Une vue ne perd pas de colonne sans être recréée.
            migrationBuilder.Sql("""
                DROP VIEW support."Devices";
                CREATE VIEW support."Devices" AS
                SELECT d."Id", d."AccountId", d."PlaceId", d."Contract" ->> 'model' AS "Model", d."Contract" ->> 'maker' AS "Maker",
                    COALESCE(d."Contract" ->> 'category', d."Category") AS "Category", d."Version", d."Sdk",
                    d."Online", d."ProtectedSecret" IS NOT NULL AS "Linked", d."CreatedAt", d."FirstSeenAt", d."LastSeenAt"
                FROM "Devices" d
                WHERE d."DeletedAt" IS NULL;
                GRANT SELECT ON support."Devices" TO kiwibi_admin;
                """);

            migrationBuilder.DropColumn(
                name: "Hardware",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "Sensors",
                table: "Devices");
        }
    }
}
