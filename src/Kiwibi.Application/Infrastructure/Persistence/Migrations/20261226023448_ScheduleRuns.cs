using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScheduleRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SkipAt",
                table: "Schedules",
                type: "timestamp with time zone",
                nullable: true);

            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité ScheduleRun.
            migrationBuilder.Sql("""
                CREATE TABLE "ScheduleRuns" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "ScheduleId" uuid NOT NULL,
                    "Result" character varying(20) NOT NULL,
                    "Error" character varying(300),
                    "CommandId" uuid,
                    CONSTRAINT "PK_ScheduleRuns" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_ScheduleRuns_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_ScheduleRuns_Schedules_ScheduleId" FOREIGN KEY ("ScheduleId")
                        REFERENCES "Schedules" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleRuns_AccountId_At",
                table: "ScheduleRuns",
                columns: new[] { "AccountId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleRuns_CommandId",
                table: "ScheduleRuns",
                column: "CommandId");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleRuns_ScheduleId",
                table: "ScheduleRuns",
                column: "ScheduleId");

            // En dernier, pour que chaque mois reçoive les index. pg_partman crée les mois à l'avance et efface
            // les mois plus anciens que la durée de conservation, réglée au démarrage.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(p_parent_table := 'public.ScheduleRuns', p_control := 'At', p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table = 'public.ScheduleRuns';""");
            migrationBuilder.DropTable(
                name: "ScheduleRuns");

            migrationBuilder.DropColumn(
                name: "SkipAt",
                table: "Schedules");
        }
    }
}
