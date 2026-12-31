using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CardHealth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CrashesPerWeek",
                table: "FleetLimits",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "WeakWifiDbm",
                table: "FleetLimits",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "LowestHeap",
                table: "Devices",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "StartedAt",
                table: "Devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WifiSignal",
                table: "Devices",
                type: "integer",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "FleetLimits",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "CrashesPerWeek", "WeakWifiDbm" },
                values: new object[] { 3, -75 });

            // Les deux nouveaux seuils sont réglables par l'administration, comme les autres.
            // L'événement que le SDK 0.9.0 envoie à chaque démarrage, nommé dans le vocabulaire commun.
            migrationBuilder.Sql("""
                GRANT UPDATE ("CrashesPerWeek", "WeakWifiDbm") ON "FleetLimits" TO kiwibi_admin;
                INSERT INTO "Signals" ("Code", "Kind", "Name", "Unit", "Decimals", "Min", "Max", "Alert") VALUES
                    ('restarted', 'Event', 'Redémarrage', NULL, 0, NULL, NULL, false)
                ON CONFLICT DO NOTHING;
                INSERT INTO "CatalogNames" ("Key", "Language", "Text") VALUES ('signal:restarted', 'en', 'Restart')
                ON CONFLICT DO NOTHING;
                """);

            // L'état du parc de l'administration compte aussi les plantages, par modèle et versions.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW support."FleetHealth" AS
                SELECT d."Contract" ->> 'model' AS "Model", d."Version", d."Sdk",
                    count(*)::int AS "Devices",
                    count(DISTINCT d."AccountId")::int AS "Accounts",
                    (count(*) FILTER (WHERE d."Online"))::int AS "Online",
                    COALESCE(sum(c."Cuts"), 0)::int AS "Cuts",
                    COALESCE(sum(c."Crashes"), 0)::int AS "Crashes"
                FROM "Devices" d
                LEFT JOIN LATERAL (
                    SELECT count(*) FILTER (WHERE e."Type" = 'Offline') AS "Cuts",
                        count(*) FILTER (WHERE e."Type" = 'Reported' AND e."Signal" = 'restarted'
                            AND e."Data" ->> 'reason' IN ('crash', 'watchdog', 'brownout')) AS "Crashes"
                    FROM "Events" e
                    WHERE e."DeviceId" = d."Id" AND e."At" >= now() - interval '7 days'
                ) c ON true
                WHERE d."DeletedAt" IS NULL AND d."ProtectedSecret" IS NOT NULL AND d."FirstSeenAt" IS NOT NULL
                GROUP BY 1, 2, 3;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM "CatalogNames" WHERE "Key" = 'signal:restarted';
                DELETE FROM "Signals" WHERE "Code" = 'restarted';
                """);
            migrationBuilder.Sql("""
                DROP VIEW support."FleetHealth";
                CREATE VIEW support."FleetHealth" AS
                SELECT d."Contract" ->> 'model' AS "Model", d."Version", d."Sdk",
                    count(*)::int AS "Devices",
                    count(DISTINCT d."AccountId")::int AS "Accounts",
                    (count(*) FILTER (WHERE d."Online"))::int AS "Online",
                    COALESCE(sum(c."Cuts"), 0)::int AS "Cuts"
                FROM "Devices" d
                LEFT JOIN LATERAL (
                    SELECT count(*) AS "Cuts" FROM "Events" e
                    WHERE e."DeviceId" = d."Id" AND e."Type" = 'Offline' AND e."At" >= now() - interval '7 days'
                ) c ON true
                WHERE d."DeletedAt" IS NULL AND d."ProtectedSecret" IS NOT NULL AND d."FirstSeenAt" IS NOT NULL
                GROUP BY 1, 2, 3;
                GRANT SELECT ON support."FleetHealth" TO kiwibi_admin;
                """);

            migrationBuilder.DropColumn(
                name: "CrashesPerWeek",
                table: "FleetLimits");

            migrationBuilder.DropColumn(
                name: "WeakWifiDbm",
                table: "FleetLimits");

            migrationBuilder.DropColumn(
                name: "LowestHeap",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "StartedAt",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "WifiSignal",
                table: "Devices");
        }
    }
}
