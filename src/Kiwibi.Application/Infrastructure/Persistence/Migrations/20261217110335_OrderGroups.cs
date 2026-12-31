using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Group",
                table: "Orders",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            // La station se choisit dans la liste que la carte annonce, et cette liste se modifie ici.
            migrationBuilder.Sql("""
                UPDATE "Orders" SET "Parameters" = '[{"code": "value", "name": "Station", "kind": 0, "required": true, "min": null, "max": 40, "choices": [], "unit": null, "choicesFrom": "radio_stations"}]'
                    WHERE "Code" = 'radio_station';
                INSERT INTO "Orders" ("Code", "Name", "LifetimeSeconds", "CanResend", "Parameters", "Warning") VALUES
                    ('radio_stations', 'Liste des stations', 30, true, '[{"code": "value", "name": "Stations", "kind": 7, "required": false, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('radio_volume', 'Volume de la radio', 30, true, '[{"code": "value", "name": "Volume", "kind": 1, "required": true, "min": 0, "max": 100, "choices": [], "unit": "%"}]', NULL)
                ON CONFLICT DO NOTHING;
                UPDATE "Orders" SET "Group" = 'Radio' WHERE "Code" IN ('radio', 'radio_station', 'radio_stations', 'radio_skip', 'radio_volume', 'radio_skin');
                UPDATE "Orders" SET "Group" = 'Réveils' WHERE "Code" IN ('ringing', 'alarm_1', 'alarm_2', 'alarm_3');
                UPDATE "Orders" SET "Group" = 'Rappels' WHERE "Code" IN ('reminder_1', 'reminder_2', 'reminder_3');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Group",
                table: "Orders");
        }
    }
}
