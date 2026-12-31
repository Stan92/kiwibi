using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class KnownDeviceTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Les premiers modèles de cartes, à choisir en ajoutant un appareil. Ce que la carte annonce elle-même
            // reste ce qui compte : le type sert à la nommer avant qu'elle se soit connectée.
            migrationBuilder.Sql("""
                INSERT INTO "DeviceTypes" ("Code", "Name", "Signals", "Orders") VALUES
                    ('companion', 'Compagnon',
                     ARRAY['temperature', 'humidity', 'pressure', 'gas_resistance', 'motion', 'air_poor', 'window_open'],
                     ARRAY['notify', 'drawing', 'ask', 'volume', 'brightness', 'idle_clock', 'screen_off', 'auto_standby', 'motion_wake', 'flip_screen',
                           'greetings', 'quotes', 'face_mood', 'night', 'alarm', 'reminder_1', 'reminder_2', 'reminder_3', 'reboot', 'shutdown']),
                    ('round_watch', 'Montre ronde',
                     ARRAY['moved'],
                     ARRAY['watch_face', 'show_page', 'radio', 'radio_station', 'radio_skip', 'radio_volume', 'radio_skin', 'radio_stations', 'ringing',
                           'alarm_1', 'alarm_2', 'alarm_3', 'brightness', 'standby', 'startup_sound', 'board_name', 'reboot']),
                    ('camera', 'Caméra',
                     ARRAY['chip_temperature', 'storage_free', 'person', 'snapshot'],
                     ARRAY['take_photo', 'photo_sending', 'person_threshold', 'motion_sensitivity', 'flip_camera', 'reboot'])
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
