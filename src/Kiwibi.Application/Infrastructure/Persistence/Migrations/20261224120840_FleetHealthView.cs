using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FleetHealthView : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Par modèle et versions : nombre de cartes et de comptes, en ligne maintenant, coupures sur 7 jours. Rien d'un compte.
            migrationBuilder.Sql("""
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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP VIEW support."FleetHealth";""");
        }
    }
}
