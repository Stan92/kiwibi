using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfflineFactsView : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Ce que Kiwibi sait d'une carte hors ligne : lu par Kiwibi (appareils du compte courant) et par
            // l'administration (aide au branchement). Les délais sont ceux de Offline.RestartTime (10 minutes) et
            // d'un démarrage récent (24 heures).
            migrationBuilder.Sql("""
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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP VIEW support."OfflineFacts";""");
        }
    }
}
