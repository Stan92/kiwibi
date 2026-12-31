using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CardLastError : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastErrorAt",
                table: "Devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastErrorCode",
                table: "Devices",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastErrorCount",
                table: "Devices",
                type: "integer",
                nullable: true);

            // La dernière erreur annoncée par la carte rejoint ce que Kiwibi sait d'une carte hors ligne.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW support."OfflineFacts" AS
                SELECT d."Id", d."AccountId", d."ProtectedSecret" IS NOT NULL AS "Linked", d."LastSeenAt",
                    COALESCE(r."Refused", 0)::int AS "Refused", r."LastRefusedAt",
                    (SELECT max(c."CreatedAt") FROM "Commands" c
                     WHERE c."DeviceId" = d."Id" AND c."Type" = 'shutdown' AND c."CreatedAt" >= d."LastSeenAt" - interval '10 minutes') AS "TurnedOffAt",
                    (SELECT max(c."CreatedAt") FROM "Commands" c
                     WHERE c."DeviceId" = d."Id" AND c."Type" = 'reboot' AND c."CreatedAt" >= d."LastSeenAt" - interval '10 minutes') AS "RestartAskedAt",
                    (SELECT l."Value" FROM "LatestValues" l WHERE l."DeviceId" = d."Id" AND l."Metric" = 'battery') AS "Battery",
                    (SELECT e."Data" ->> 'reason' FROM "Events" e
                     WHERE e."DeviceId" = d."Id" AND e."Type" = 'Reported' AND e."Signal" = 'restarted'
                       AND e."At" >= d."LastSeenAt" - interval '24 hours'
                     ORDER BY e."At" DESC LIMIT 1) AS "LastRestartReason",
                    d."WifiSignal" AS "Wifi",
                    d."LastErrorCode", d."LastErrorCount", d."LastErrorAt"
                FROM "Devices" d
                LEFT JOIN LATERAL (
                    SELECT sum(x."Count") AS "Refused", max(x."LastAt") AS "LastRefusedAt" FROM "ConnectionRefusals" x
                    WHERE x."DeviceId" = d."Id" AND x."LastAt" > COALESCE(d."LastSeenAt", d."CreatedAt")
                ) r ON true
                WHERE NOT d."Online";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // La vue d'avant, sans ces colonnes (on ne retire pas de colonnes d'une vue en la remplaçant).
            migrationBuilder.Sql("""
                DROP VIEW support."OfflineFacts";
                CREATE VIEW support."OfflineFacts" AS
                SELECT d."Id", d."AccountId", d."ProtectedSecret" IS NOT NULL AS "Linked", d."LastSeenAt",
                    COALESCE(r."Refused", 0)::int AS "Refused", r."LastRefusedAt",
                    (SELECT max(c."CreatedAt") FROM "Commands" c
                     WHERE c."DeviceId" = d."Id" AND c."Type" = 'shutdown' AND c."CreatedAt" >= d."LastSeenAt" - interval '10 minutes') AS "TurnedOffAt",
                    (SELECT max(c."CreatedAt") FROM "Commands" c
                     WHERE c."DeviceId" = d."Id" AND c."Type" = 'reboot' AND c."CreatedAt" >= d."LastSeenAt" - interval '10 minutes') AS "RestartAskedAt",
                    (SELECT l."Value" FROM "LatestValues" l WHERE l."DeviceId" = d."Id" AND l."Metric" = 'battery') AS "Battery",
                    (SELECT e."Data" ->> 'reason' FROM "Events" e
                     WHERE e."DeviceId" = d."Id" AND e."Type" = 'Reported' AND e."Signal" = 'restarted'
                       AND e."At" >= d."LastSeenAt" - interval '24 hours'
                     ORDER BY e."At" DESC LIMIT 1) AS "LastRestartReason",
                    d."WifiSignal" AS "Wifi"
                FROM "Devices" d
                LEFT JOIN LATERAL (
                    SELECT sum(x."Count") AS "Refused", max(x."LastAt") AS "LastRefusedAt" FROM "ConnectionRefusals" x
                    WHERE x."DeviceId" = d."Id" AND x."LastAt" > COALESCE(d."LastSeenAt", d."CreatedAt")
                ) r ON true
                WHERE NOT d."Online";
                GRANT SELECT ON support."OfflineFacts" TO kiwibi_admin;
                """);
            migrationBuilder.DropColumn(
                name: "LastErrorAt",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "LastErrorCode",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "LastErrorCount",
                table: "Devices");
        }
    }
}
