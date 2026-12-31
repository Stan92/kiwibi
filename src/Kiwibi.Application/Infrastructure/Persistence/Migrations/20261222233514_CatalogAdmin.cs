using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CatalogAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // L'administration tient le vocabulaire commun. Un code ne change jamais (les cartes l'envoient), ni la sorte
            // d'un signal ; un ordre interne, envoyé par Kiwibi lui-même, ne s'ajoute, ne se modifie ni ne se supprime.
            // Kiwibi, propriétaire des tables, n'est pas concerné par ces règles.
            migrationBuilder.Sql("""
                GRANT SELECT, DELETE ON "Signals", "Orders" TO kiwibi_admin;
                GRANT INSERT ("Code", "Kind", "Name", "Unit", "Decimals", "Min", "Max", "Alert") ON "Signals" TO kiwibi_admin;
                GRANT UPDATE ("Name", "Unit", "Decimals", "Min", "Max", "Alert") ON "Signals" TO kiwibi_admin;
                GRANT INSERT ("Code", "Name", "LifetimeSeconds", "CanResend", "Parameters", "Warning", "Group") ON "Orders" TO kiwibi_admin;
                GRANT UPDATE ("Name", "LifetimeSeconds", "CanResend", "Parameters", "Warning", "Group") ON "Orders" TO kiwibi_admin;

                ALTER TABLE "Orders" ENABLE ROW LEVEL SECURITY;
                CREATE POLICY admin_read ON "Orders" FOR SELECT TO kiwibi_admin USING (true);
                CREATE POLICY admin_add ON "Orders" FOR INSERT TO kiwibi_admin WITH CHECK (NOT "Internal");
                CREATE POLICY admin_change ON "Orders" FOR UPDATE TO kiwibi_admin USING (NOT "Internal") WITH CHECK (NOT "Internal");
                CREATE POLICY admin_remove ON "Orders" FOR DELETE TO kiwibi_admin USING (NOT "Internal");
                """);

            // Combien de fois un code sert chez les clients : seulement des nombres, rien d'un compte. Une mesure ou un
            // événement suivi d'un point (« temperature.outside ») est le même code. Les événements comptent sur 90 jours.
            migrationBuilder.Sql("""
                CREATE VIEW support."CatalogUses" AS
                SELECT split_part("Metric", '.', 1) AS "Code", 'Signal' AS "Kind", 'devices' AS "Source", count(DISTINCT "DeviceId")::int AS "Uses"
                    FROM "LatestValues" GROUP BY 1
                UNION ALL
                SELECT split_part("Signal", '.', 1), 'Signal', 'events', count(DISTINCT "DeviceId")::int
                    FROM "Events" WHERE "Signal" IS NOT NULL AND "At" > now() - interval '90 days' GROUP BY 1
                UNION ALL
                SELECT split_part("Signal", '.', 1), 'Signal', 'rules', count(*)::int FROM "AlertRules" WHERE "Signal" IS NOT NULL GROUP BY 1
                UNION ALL
                SELECT split_part("Signal", '.', 1), 'Signal', 'scenarios', count(*)::int FROM "Scenarios" WHERE "Signal" IS NOT NULL GROUP BY 1
                UNION ALL
                SELECT "Type", 'Order', 'schedules', count(*)::int FROM "Schedules" GROUP BY 1
                UNION ALL
                SELECT "Type", 'Order', 'favorites', count(*)::int FROM "Favorites" GROUP BY 1
                UNION ALL
                SELECT step ->> 'type', 'Order', 'scenarios', count(DISTINCT s."Id")::int
                    FROM "Scenarios" s, jsonb_array_elements(s."Steps" || CASE WHEN jsonb_typeof(s."ReturnStep") = 'object'
                        THEN jsonb_build_array(s."ReturnStep") ELSE '[]'::jsonb END) step
                    WHERE step ->> 'type' IS NOT NULL GROUP BY 1;

                GRANT SELECT ON support."CatalogUses" TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP VIEW support."CatalogUses";
                DROP POLICY admin_read ON "Orders";
                DROP POLICY admin_add ON "Orders";
                DROP POLICY admin_change ON "Orders";
                DROP POLICY admin_remove ON "Orders";
                ALTER TABLE "Orders" DISABLE ROW LEVEL SECURITY;
                REVOKE ALL ON "Signals", "Orders" FROM kiwibi_admin;
                """);
        }
    }
}
