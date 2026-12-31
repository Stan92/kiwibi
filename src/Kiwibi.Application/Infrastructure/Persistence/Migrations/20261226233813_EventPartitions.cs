using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Le journal des événements passe en table découpée par mois, gérée par pg_partman comme les autres journaux. La
    /// table existante est recopiée : rien ne se perd. Écrit à la main : EF Core ne sait pas découper une table.
    /// </summary>
    public partial class EventPartitions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Une clé étrangère vers une table découpée empêche pg_partman d'en effacer les mois (essayé) : la photo
            // recopie ce qu'elle lisait de son événement (date, signal) et part avec son appareil.
            migrationBuilder.AddColumn<string>(
                name: "Signal",
                table: "Photos",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "Photos" p SET "Signal" = e."Signal", "At" = e."At" FROM "Events" e WHERE e."Id" = p."EventId";
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Photos_Events_EventId",
                table: "Photos");

            migrationBuilder.AddForeignKey(
                name: "FK_Photos_Devices_DeviceId",
                table: "Photos",
                column: "DeviceId",
                principalTable: "Devices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            // L'ancienne table est mise de côté. Ses index sont retirés : leurs noms vont à la nouvelle.
            migrationBuilder.Sql("""
                ALTER TABLE "Events" RENAME TO "EventsBefore";
                ALTER TABLE "EventsBefore" RENAME CONSTRAINT "PK_Events" TO "PK_EventsBefore";
                DROP INDEX "IX_Events_AccountId_At", "IX_Events_DeviceId_At", "IX_Events_DeviceId_MessageId";
                """);

            migrationBuilder.Sql(Table(partitioned: true));

            migrationBuilder.CreateIndex(
                name: "IX_Events_AccountId_At",
                table: "Events",
                columns: new[] { "AccountId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Events_DeviceId_At",
                table: "Events",
                columns: new[] { "DeviceId", "At" });

            // Un message rejoué par une carte qui date ses messages porte la même date : la base l'écarte encore.
            // Celui d'une carte sans heure porte sa date de réception : MessageStore le cherche lui-même.
            migrationBuilder.CreateIndex(
                name: "IX_Events_DeviceId_MessageId_At",
                table: "Events",
                columns: new[] { "DeviceId", "MessageId", "At" },
                unique: true,
                filter: "\"MessageId\" IS NOT NULL");

            // Après les index, pour que chaque mois les reçoive. Les mois partent du plus ancien événement gardé,
            // pour que tout trouve sa place ; pg_partman crée aussi les mois à venir et efface ceux plus anciens
            // que la durée de conservation, réglée au démarrage.
            migrationBuilder.Sql("""
                DO $$
                DECLARE first timestamptz := (SELECT date_trunc('month', coalesce(min("At"), now())) FROM "EventsBefore");
                BEGIN
                    PERFORM partman.create_parent(p_parent_table := 'public.Events', p_control := 'At', p_interval := '1 month',
                        p_premake := 4, p_start_partition := first::text);
                END $$;
                """);

            migrationBuilder.Sql($"""
                INSERT INTO "Events" ({Columns}) SELECT {Columns} FROM "EventsBefore";
                {Rewire("EventsBefore", "Events")}
                DROP TABLE "EventsBefore";
                ANALYZE "Events";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "Events" RENAME TO "EventsBefore";
                ALTER TABLE "EventsBefore" RENAME CONSTRAINT "PK_Events" TO "PK_EventsBefore";
                DROP INDEX "IX_Events_AccountId_At", "IX_Events_DeviceId_At", "IX_Events_DeviceId_MessageId_At";
                DELETE FROM partman.part_config WHERE parent_table = 'public.Events';
                DROP TABLE IF EXISTS partman."template_public_Events";
                """);

            migrationBuilder.Sql(Table(partitioned: false));

            migrationBuilder.CreateIndex(
                name: "IX_Events_AccountId_At",
                table: "Events",
                columns: new[] { "AccountId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Events_DeviceId_At",
                table: "Events",
                columns: new[] { "DeviceId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Events_DeviceId_MessageId",
                table: "Events",
                columns: new[] { "DeviceId", "MessageId" },
                unique: true,
                filter: "\"MessageId\" IS NOT NULL");

            // Un message gardé deux fois (deux dates) ne l'est plus qu'une ; une photo sans événement part.
            migrationBuilder.Sql($"""
                INSERT INTO "Events" ({Columns}) SELECT {Columns} FROM "EventsBefore" ORDER BY "At" ON CONFLICT DO NOTHING;
                {Rewire("EventsBefore", "Events")}
                DROP TABLE "EventsBefore";
                DELETE FROM "Photos" p WHERE NOT EXISTS (SELECT 1 FROM "Events" e WHERE e."Id" = p."EventId");
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Photos_Devices_DeviceId",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "Signal",
                table: "Photos");

            migrationBuilder.AddForeignKey(
                name: "FK_Photos_Events_EventId",
                table: "Photos",
                column: "EventId",
                principalTable: "Events",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        private const string Columns = """
            "Id", "AccountId", "DeviceId", "Type", "Data", "At", "MessageId", "Signal"
            """;

        /// <summary>La table des événements, découpée par mois ou d'un seul tenant. Les colonnes sont celles de DeviceEvent.</summary>
        private static string Table(bool partitioned) => $"""
            CREATE TABLE "Events" (
                "Id" uuid NOT NULL,
                "AccountId" uuid NOT NULL,
                "DeviceId" character varying(20) NOT NULL,
                "Type" character varying(20) NOT NULL,
                "Data" jsonb NOT NULL,
                "At" timestamp with time zone NOT NULL,
                "MessageId" character varying(64),
                "Signal" character varying(40),
                CONSTRAINT "PK_Events" PRIMARY KEY ({(partitioned ? "\"Id\", \"At\"" : "\"Id\"")}),
                CONSTRAINT "FK_Events_Accounts_AccountId" FOREIGN KEY ("AccountId")
                    REFERENCES "Accounts" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_Events_Devices_DeviceId" FOREIGN KEY ("DeviceId")
                    REFERENCES "Devices" ("Id") ON DELETE CASCADE
            ){(partitioned ? " PARTITION BY RANGE (\"At\")" : "")};
            """;

        /// <summary>
        /// Les vues qui lisent l'ancienne table (celles de l'administration, <c>support.*</c>) lisent désormais la
        /// nouvelle. Réécrites sur place : elles gardent leurs droits et les vues qui s'appuient sur elles.
        /// </summary>
        private static string Rewire(string from, string to) => $$"""
            DO $$
            DECLARE v regclass;
            BEGIN
                FOR v IN SELECT DISTINCT r.ev_class::regclass FROM pg_depend d JOIN pg_rewrite r ON r.oid = d.objid
                         WHERE d.refobjid = '"{{from}}"'::regclass AND r.ev_class <> d.refobjid
                LOOP
                    EXECUTE format('CREATE OR REPLACE VIEW %s AS %s', v, replace(pg_get_viewdef(v), '"{{from}}"', '"{{to}}"'));
                END LOOP;
            END $$;
            """;
    }
}
