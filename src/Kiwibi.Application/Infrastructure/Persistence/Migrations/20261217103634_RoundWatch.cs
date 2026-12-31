using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RoundWatch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Les réglages d'une carte à montre, radio et réveils ; utilisables par toute carte qui les annonce.
            migrationBuilder.Sql("""
                INSERT INTO "Orders" ("Code", "Name", "LifetimeSeconds", "CanResend", "Parameters", "Warning") VALUES
                    ('watch_face', 'Cadran de la montre', 30, true, '[{"code": "value", "name": "Cadran", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "aurora", "name": "Aurore"}, {"code": "orbits", "name": "Orbites"}, {"code": "atelier", "name": "Atelier"}, {"code": "chrono", "name": "Chronographe"}, {"code": "moon", "name": "Lune"}, {"code": "lume", "name": "Lume"}], "unit": null}]', NULL),
                    ('show_page', 'Afficher une page', 30, false, '[{"code": "value", "name": "Page", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "watch", "name": "Montre"}, {"code": "weather", "name": "Météo"}, {"code": "alarm", "name": "Réveil"}, {"code": "radio", "name": "Radio"}, {"code": "settings", "name": "Réglages"}, {"code": "game", "name": "Jeu"}, {"code": "menu", "name": "Menu"}], "unit": null}]', NULL),
                    ('radio', 'Radio', 30, true, '[{"code": "value", "name": "Radio", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('radio_skip', 'Changer de station', 30, false, '[{"code": "value", "name": "Station", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "previous", "name": "Précédente"}, {"code": "next", "name": "Suivante"}], "unit": null}]', NULL),
                    ('radio_station', 'Station de radio', 30, true, '[{"code": "value", "name": "Nom de la station", "kind": 0, "required": true, "min": null, "max": 40, "choices": [], "unit": null}]', NULL),
                    ('radio_skin', 'Habillage de la radio', 30, true, '[{"code": "value", "name": "Habillage", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "ring", "name": "Anneau"}, {"code": "neon", "name": "Onde néon"}], "unit": null}]', NULL),
                    ('ringing', 'Réveil qui sonne', 30, false, '[{"code": "value", "name": "Action", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "snooze", "name": "Encore 5 min"}, {"code": "stop", "name": "Arrêter"}], "unit": null}]', NULL),
                    ('alarm_1', 'Réveil 1', 30, true, '[{"code": "enabled", "name": "Actif", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "time", "name": "Heure", "kind": 4, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "days", "name": "Jours (aucun : une seule fois)", "kind": 5, "required": false, "min": null, "max": null, "choices": [], "unit": null}, {"code": "sound", "name": "Son", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "radio", "name": "Radio"}, {"code": "melody", "name": "Mélodie"}], "unit": null}]', NULL),
                    ('alarm_2', 'Réveil 2', 30, true, '[{"code": "enabled", "name": "Actif", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "time", "name": "Heure", "kind": 4, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "days", "name": "Jours (aucun : une seule fois)", "kind": 5, "required": false, "min": null, "max": null, "choices": [], "unit": null}, {"code": "sound", "name": "Son", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "radio", "name": "Radio"}, {"code": "melody", "name": "Mélodie"}], "unit": null}]', NULL),
                    ('alarm_3', 'Réveil 3', 30, true, '[{"code": "enabled", "name": "Actif", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "time", "name": "Heure", "kind": 4, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "days", "name": "Jours (aucun : une seule fois)", "kind": 5, "required": false, "min": null, "max": null, "choices": [], "unit": null}, {"code": "sound", "name": "Son", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "radio", "name": "Radio"}, {"code": "melody", "name": "Mélodie"}], "unit": null}]', NULL),
                    ('standby', 'Mise en veille de l''écran', 30, true, '[{"code": "value", "name": "Délai", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "60", "name": "1 min"}, {"code": "120", "name": "2 min"}, {"code": "300", "name": "5 min"}, {"code": "600", "name": "10 min"}, {"code": "1800", "name": "30 min"}, {"code": "0", "name": "Jamais"}], "unit": null}]', NULL),
                    ('startup_sound', 'Deux notes au démarrage', 30, true, '[{"code": "value", "name": "Deux notes au démarrage", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}]', NULL),
                    ('board_name', 'Nom de l''appareil sur le réseau', 30, true, '[{"code": "value", "name": "Nom", "kind": 0, "required": true, "min": null, "max": 24, "choices": [], "unit": null}]', 'L''adresse de sa page web sur le réseau local changera aussi.')
                ON CONFLICT DO NOTHING;
                INSERT INTO "Signals" ("Code", "Kind", "Name", "Unit", "Decimals", "Min", "Max", "Alert") VALUES
                    ('moved', 'Event', 'Appareil déplacé', NULL, 0, NULL, NULL, false)
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
