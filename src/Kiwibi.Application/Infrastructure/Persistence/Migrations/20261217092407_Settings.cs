using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Settings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Warning",
                table: "Orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            // Des réglages courants, utilisables par toute carte qui les annonce.
            migrationBuilder.Sql("""
                UPDATE "Orders" SET "Warning" = 'L''appareil sera hors ligne quelques instants.' WHERE "Code" = 'reboot';
                INSERT INTO "Orders" ("Code", "Name", "LifetimeSeconds", "CanResend", "Parameters", "Warning") VALUES
                    ('volume', 'Volume', 30, true, '[{"code": "value", "name": "Volume", "kind": 1, "required": true, "min": 0, "max": 100, "choices": [], "unit": "%"}]', NULL),
                    ('brightness', 'Luminosité de l''écran', 30, true, '[{"code": "value", "name": "Luminosité", "kind": 1, "required": true, "min": 10, "max": 100, "choices": [], "unit": "%"}]', NULL),
                    ('flip_screen', 'Écran retourné', 30, true, '[{"code": "value", "name": "Écran retourné", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('idle_clock', 'Horloge de veille après', 30, true, '[{"code": "value", "name": "Délai", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "60", "name": "1 min"}, {"code": "300", "name": "5 min"}, {"code": "900", "name": "15 min"}, {"code": "0", "name": "Jamais"}], "unit": null}]', NULL),
                    ('auto_standby', 'Veille automatique de l''écran', 30, true, '[{"code": "value", "name": "Veille automatique", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('screen_off', 'Écran éteint après', 30, true, '[{"code": "value", "name": "Délai", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "300", "name": "5 min"}, {"code": "900", "name": "15 min"}, {"code": "3600", "name": "1 h"}, {"code": "0", "name": "Jamais"}], "unit": null}]', NULL),
                    ('motion_wake', 'Réveil de l''écran au mouvement', 30, true, '[{"code": "value", "name": "Réveil au mouvement", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('greetings', 'Bonjour et bonsoir', 30, true, '[{"code": "value", "name": "Bonjour et bonsoir", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('quotes', 'Citation sous l''horloge', 30, true, '[{"code": "value", "name": "Citation", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('face_mood', 'Humeur du visage', 30, true, '[{"code": "value", "name": "Humeur du visage", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('night', 'Plage de nuit', 30, true, '[{"code": "enabled", "name": "Active", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "from", "name": "De", "kind": 4, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "to", "name": "À", "kind": 4, "required": true, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('alarm', 'Réveil', 30, true, '[{"code": "enabled", "name": "Actif", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "time", "name": "Heure", "kind": 4, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "days", "name": "Jours", "kind": 5, "required": false, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('reminder_1', 'Rappel 1', 30, true, '[{"code": "enabled", "name": "Actif", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "time", "name": "Heure", "kind": 4, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "days", "name": "Jours", "kind": 5, "required": false, "min": null, "max": null, "choices": [], "unit": null}, {"code": "text", "name": "Texte", "kind": 0, "required": false, "min": null, "max": 60, "choices": [], "unit": null}]', NULL),
                    ('reminder_2', 'Rappel 2', 30, true, '[{"code": "enabled", "name": "Actif", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "time", "name": "Heure", "kind": 4, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "days", "name": "Jours", "kind": 5, "required": false, "min": null, "max": null, "choices": [], "unit": null}, {"code": "text", "name": "Texte", "kind": 0, "required": false, "min": null, "max": 60, "choices": [], "unit": null}]', NULL),
                    ('reminder_3', 'Rappel 3', 30, true, '[{"code": "enabled", "name": "Actif", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "time", "name": "Heure", "kind": 4, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "days", "name": "Jours", "kind": 5, "required": false, "min": null, "max": null, "choices": [], "unit": null}, {"code": "text", "name": "Texte", "kind": 0, "required": false, "min": null, "max": 60, "choices": [], "unit": null}]', NULL),
                    ('ask', 'Poser une question', 30, false, '[{"code": "question", "name": "Question", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "air_etat", "name": "L''air de la pièce"}, {"code": "air_conseil", "name": "Un conseil pour l''air"}, {"code": "aerer", "name": "Faut-il aérer ?"}, {"code": "meteo", "name": "La météo"}, {"code": "sortie", "name": "Comment s''habiller ?"}, {"code": "prevision", "name": "Les prévisions"}, {"code": "parapluie", "name": "Un parapluie ?"}, {"code": "barometre", "name": "Le baromètre"}], "unit": null}]', NULL),
                    ('shutdown', 'Éteindre l''appareil', 30, false, '[]', 'Une fois éteint, il ne peut plus être rallumé d''ici : il faudra le débrancher puis le rebrancher.')
                ON CONFLICT DO NOTHING;
                INSERT INTO "Signals" ("Code", "Kind", "Name", "Unit", "Decimals", "Min", "Max", "Alert") VALUES
                    ('window_open', 'Event', 'Fenêtre ouverte', NULL, 0, NULL, NULL, false),
                    ('air_poor', 'Event', 'Air à renouveler', NULL, 0, NULL, NULL, true)
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Warning",
                table: "Orders");
        }
    }
}
