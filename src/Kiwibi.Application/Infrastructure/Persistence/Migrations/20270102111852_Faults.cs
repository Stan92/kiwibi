using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FaultCursors",
                columns: table => new
                {
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    SweptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FaultCursors", x => x.AccountId);
                    table.ForeignKey(
                        name: "FK_FaultCursors_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité Fault.
            migrationBuilder.Sql("""
                CREATE TABLE "Faults" (
                    "Id" uuid NOT NULL,
                    "EndedAt" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "DeviceId" character varying(20) NOT NULL,
                    "Kind" character varying(20) NOT NULL,
                    "Element" character varying(40),
                    "Since" timestamp with time zone NOT NULL,
                    "Cause" character varying(30) NOT NULL,
                    "Data" jsonb NOT NULL,
                    "GroupId" uuid,
                    CONSTRAINT "PK_Faults" PRIMARY KEY ("Id", "EndedAt"),
                    CONSTRAINT "FK_Faults_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_Faults_Devices_DeviceId" FOREIGN KEY ("DeviceId")
                        REFERENCES "Devices" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("EndedAt");
                """);

            migrationBuilder.CreateTable(
                name: "OpenFaults",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceId = table.Column<string>(type: "character varying(20)", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Element = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Cause = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Data = table.Column<string>(type: "jsonb", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpenFaults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OpenFaults_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OpenFaults_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Faults_AccountId_Since",
                table: "Faults",
                columns: new[] { "AccountId", "Since" });

            migrationBuilder.CreateIndex(
                name: "IX_Faults_DeviceId_Since",
                table: "Faults",
                columns: new[] { "DeviceId", "Since" });

            migrationBuilder.CreateIndex(
                name: "IX_OpenFaults_AccountId",
                table: "OpenFaults",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_OpenFaults_DeviceId_Kind_Element",
                table: "OpenFaults",
                columns: new[] { "DeviceId", "Kind", "Element" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            // En dernier, pour que chaque mois reçoive les index. pg_partman crée les mois à l'avance et efface
            // les mois plus anciens que la durée de conservation, réglée au démarrage.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(p_parent_table := 'public.Faults', p_control := 'EndedAt', p_interval := '1 month', p_premake := 4,
                    p_start_partition := date_trunc('month', now() - interval '12 months')::text);

                -- Les coupures déjà connues par le journal des événements, sans leur cause ; sans celles qu'une commande a demandées.
                CREATE TEMP TABLE cuts ON COMMIT DROP AS
                    WITH moves AS (
                        SELECT "Id", "AccountId", "DeviceId", "Type", "At", lag("Type") OVER w AS before
                        FROM "Events" WHERE "Type" IN ('Offline', 'Online') AND "At" >= date_trunc('month', now() - interval '12 months')
                        WINDOW w AS (PARTITION BY "DeviceId" ORDER BY "Id")),
                    turns AS (SELECT *, lead("At") OVER (PARTITION BY "DeviceId" ORDER BY "Id") AS back FROM moves WHERE before IS DISTINCT FROM "Type")
                    SELECT "Id", "AccountId", "DeviceId", "At", back FROM turns t WHERE "Type" = 'Offline' AND NOT EXISTS (
                        SELECT 1 FROM "Commands" c WHERE c."DeviceId" = t."DeviceId" AND c."CreatedAt" BETWEEN t."At" - interval '2 minutes' AND t."At" + interval '30 seconds'
                            AND (c."Type" = 'shutdown' OR (c."Type" = 'reboot' AND back - t."At" <= interval '10 minutes')));

                INSERT INTO "Faults" ("Id", "EndedAt", "AccountId", "DeviceId", "Kind", "Since", "Cause", "Data")
                    SELECT "Id", greatest(back, "At"), "AccountId", "DeviceId", 'Offline', "At", 'Unknown', '{}' FROM cuts WHERE back IS NOT NULL;
                INSERT INTO "OpenFaults" ("Id", "AccountId", "DeviceId", "Kind", "Since", "Cause", "Data")
                    SELECT c."Id", c."AccountId", c."DeviceId", 'Offline', c."At", 'Unknown', '{}' FROM cuts c
                    JOIN "Devices" d ON d."Id" = c."DeviceId" JOIN "Accounts" a ON a."Id" = c."AccountId"
                    WHERE c.back IS NULL AND NOT d."Online" AND NOT d."OffExpected" AND d."DeletedAt" IS NULL AND (d."ProtectedSecret" IS NOT NULL OR d."Bought")
                        AND a."SuspendedAt" IS NULL;
                INSERT INTO "Faults" ("Id", "EndedAt", "AccountId", "DeviceId", "Kind", "Element", "Since", "Cause", "Data")
                    SELECT "Id", "At", "AccountId", "DeviceId", 'Command', "Data" ->> 'element', "At", CASE "Type" WHEN 'CommandFailed' THEN 'Refused' ELSE 'NoAnswer' END,
                        jsonb_strip_nulls(jsonb_build_object('command', "Data" ->> 'command', 'error', "Data" ->> 'error'))
                    FROM "Events" WHERE "Type" IN ('CommandFailed', 'CommandExpired') AND "Data" ->> 'command' <> 'unlink'
                        AND "At" >= date_trunc('month', now() - interval '12 months');
                INSERT INTO "Faults" ("Id", "EndedAt", "AccountId", "DeviceId", "Kind", "Since", "Cause", "Data")
                    SELECT "Id", "At", "AccountId", "DeviceId", 'Restart', "At",
                        CASE "Data" ->> 'reason' WHEN 'crash' THEN 'Crash' WHEN 'watchdog' THEN 'Watchdog' ELSE 'Brownout' END, '{}'
                    FROM "Events" WHERE "Type" = 'Reported' AND "Signal" = 'restarted' AND "Data" ->> 'reason' IN ('crash', 'watchdog', 'brownout')
                        AND "At" >= date_trunc('month', now() - interval '12 months');

                INSERT INTO "FaultCursors" ("AccountId", "EventId", "SweptAt")
                    SELECT DISTINCT ON ("AccountId") "AccountId", "Id", now() - interval '1 day' FROM "Events" ORDER BY "AccountId", "Id" DESC;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM partman.part_config WHERE parent_table = 'public.Faults';");
            migrationBuilder.DropTable(
                name: "FaultCursors");

            migrationBuilder.DropTable(
                name: "Faults");

            migrationBuilder.DropTable(
                name: "OpenFaults");
        }
    }
}
