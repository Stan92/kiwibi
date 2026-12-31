using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Photos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Photos",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceId = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Photos", x => x.EventId);
                    table.ForeignKey(
                        name: "FK_Photos_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Photos_At",
                table: "Photos",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_Photos_DeviceId_At",
                table: "Photos",
                columns: new[] { "DeviceId", "At" });

            // Une carte avec caméra ; utilisable par toute carte qui annonce ces ordres.
            migrationBuilder.Sql("""
                INSERT INTO "Orders" ("Code", "Name", "LifetimeSeconds", "CanResend", "Parameters", "Group") VALUES
                    ('take_photo', 'Prendre une photo', 30, false, '[]', 'Caméra'),
                    ('photo_sending', 'Photos envoyées', 30, true, '[{"code": "value", "name": "Photos envoyées", "kind": 2, "required": true, "min": null, "max": null, "choices": [{"code": "person", "name": "Personne détectée"}, {"code": "motion", "name": "Tout mouvement"}, {"code": "off", "name": "Aucune"}], "unit": null}]', 'Caméra'),
                    ('person_threshold', 'Score à partir duquel une personne est détectée', 30, true, '[{"code": "value", "name": "Score", "kind": 1, "required": true, "min": 1, "max": 99, "choices": [], "unit": null}]', 'Caméra'),
                    ('motion_sensitivity', 'Sensibilité au mouvement', 30, true, '[{"code": "value", "name": "Sensibilité", "kind": 1, "required": true, "min": 1, "max": 10, "choices": [], "unit": null}]', 'Caméra'),
                    ('flip_camera', 'Image retournée', 30, true, '[{"code": "value", "name": "Image retournée", "kind": 3, "required": true, "min": null, "max": null, "choices": [], "unit": null}]', 'Caméra')
                ON CONFLICT DO NOTHING;
                INSERT INTO "Signals" ("Code", "Kind", "Name", "Unit", "Decimals", "Min", "Max", "Alert") VALUES
                    ('person', 'Event', 'Personne détectée', NULL, 0, NULL, NULL, false),
                    ('snapshot', 'Event', 'Photo demandée', NULL, 0, NULL, NULL, false),
                    ('chip_temperature', 'Measure', 'Température de la puce', '°C', 0, -60, 150, false),
                    ('storage_free', 'Measure', 'Place libre sur la carte mémoire', '%', 0, 0, 100, false)
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Photos");
        }
    }
}
