using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Silences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AwayUntil",
                table: "AlertRules",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Silence",
                table: "AlertRules",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WatchedFrom",
                table: "AlertRules",
                type: "timestamp with time zone",
                nullable: true);

            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité ElementChange.
            migrationBuilder.Sql("""
                CREATE TABLE "ElementChanges" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "DeviceId" character varying(20) NOT NULL,
                    "Element" character varying(40) NOT NULL,
                    "Signal" character varying(40) NOT NULL,
                    "Value" character varying(100) NOT NULL,
                    CONSTRAINT "PK_ElementChanges" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_ElementChanges_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_ElementChanges_Devices_DeviceId" FOREIGN KEY ("DeviceId")
                        REFERENCES "Devices" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ElementChanges_AccountId",
                table: "ElementChanges",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_ElementChanges_DeviceId_At",
                table: "ElementChanges",
                columns: new[] { "DeviceId", "At" });

            // En dernier, pour que chaque mois reçoive les index. pg_partman crée les mois à l'avance et efface
            // les mois plus anciens que la durée de conservation, réglée au démarrage.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(p_parent_table := 'public.ElementChanges', p_control := 'At', p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table = 'public.ElementChanges';""");
            migrationBuilder.DropTable(
                name: "ElementChanges");

            migrationBuilder.DropColumn(
                name: "AwayUntil",
                table: "AlertRules");

            migrationBuilder.DropColumn(
                name: "Silence",
                table: "AlertRules");

            migrationBuilder.DropColumn(
                name: "WatchedFrom",
                table: "AlertRules");
        }
    }
}
