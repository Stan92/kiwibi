using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Catalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MessageId",
                table: "Events",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Signal",
                table: "Events",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Type",
                table: "Devices",
                type: "character varying(40)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeviceTypes",
                columns: table => new
                {
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Signals = table.Column<string[]>(type: "text[]", nullable: false),
                    Orders = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeviceTypes", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "Orders",
                columns: table => new
                {
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    LifetimeSeconds = table.Column<int>(type: "integer", nullable: false),
                    CanResend = table.Column<bool>(type: "boolean", nullable: false),
                    Parameters = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Orders", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "Signals",
                columns: table => new
                {
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Unit = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    Decimals = table.Column<int>(type: "integer", nullable: false),
                    Min = table.Column<double>(type: "double precision", nullable: true),
                    Max = table.Column<double>(type: "double precision", nullable: true),
                    Alert = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Signals", x => x.Code);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Events_DeviceId_MessageId",
                table: "Events",
                columns: new[] { "DeviceId", "MessageId" },
                unique: true,
                filter: "\"MessageId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Devices_Type",
                table: "Devices",
                column: "Type");

            migrationBuilder.AddForeignKey(
                name: "FK_Devices_DeviceTypes_Type",
                table: "Devices",
                column: "Type",
                principalTable: "DeviceTypes",
                principalColumn: "Code",
                onDelete: ReferentialAction.Restrict);

            // Le catalogue de départ, modifiable ensuite dans l'administration.
            migrationBuilder.Sql("""
                INSERT INTO "Signals" ("Code", "Kind", "Name", "Unit", "Decimals", "Min", "Max", "Alert") VALUES
                    ('temperature', 'Measure', 'Température', '°C', 1, -60, 150, false),
                    ('humidity', 'Measure', 'Humidité', '%', 0, 0, 100, false),
                    ('pressure', 'Measure', 'Pression', 'hPa', 0, 300, 1200, false),
                    ('light', 'Measure', 'Lumière', 'lux', 0, 0, NULL, false),
                    ('sound', 'Measure', 'Bruit', 'dB', 0, 0, 200, false),
                    ('gas_resistance', 'Measure', 'Résistance du capteur de gaz', 'Ω', 0, 0, NULL, false),
                    ('gas_level', 'Measure', 'Niveau de gaz (brut)', '%', 0, 0, 100, false),
                    ('motion', 'Event', 'Mouvement', NULL, 0, NULL, NULL, false),
                    ('gas_alarm', 'Event', 'Alerte de gaz', NULL, 0, NULL, NULL, true);

                INSERT INTO "Orders" ("Code", "Name", "LifetimeSeconds", "CanResend", "Parameters") VALUES
                    ('notify', 'Afficher un message', 3600, true, '[
                        {"code":"title","name":"Titre du message","kind":0,"required":false,"min":null,"max":60,"choices":[]},
                        {"code":"text","name":"Message à afficher","kind":0,"required":true,"min":null,"max":500,"choices":[]}]'),
                    ('switch', 'Lampe ou prise', 30, true, '[
                        {"code":"state","name":"État","kind":2,"required":true,"min":null,"max":null,
                         "choices":[{"code":"on","name":"Allumer"},{"code":"off","name":"Éteindre"}]}]'),
                    ('reboot', 'Redémarrer', 30, false, '[]');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Devices_DeviceTypes_Type",
                table: "Devices");

            migrationBuilder.DropTable(
                name: "DeviceTypes");

            migrationBuilder.DropTable(
                name: "Orders");

            migrationBuilder.DropTable(
                name: "Signals");

            migrationBuilder.DropIndex(
                name: "IX_Events_DeviceId_MessageId",
                table: "Events");

            migrationBuilder.DropIndex(
                name: "IX_Devices_Type",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "MessageId",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "Signal",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "Devices");
        }
    }
}
