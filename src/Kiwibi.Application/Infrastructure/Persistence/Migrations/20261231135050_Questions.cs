using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Questions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité Question.
            migrationBuilder.Sql("""
                CREATE TABLE "Questions" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "PlaceId" uuid NOT NULL,
                    "ScenarioId" uuid NOT NULL,
                    "RunId" uuid NOT NULL,
                    "Texts" jsonb NOT NULL,
                    "ExpiresAt" timestamp with time zone NOT NULL,
                    "Yes" boolean,
                    "By" uuid,
                    "AnsweredAt" timestamp with time zone,
                    CONSTRAINT "PK_Questions" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_Questions_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_Questions_Places_PlaceId" FOREIGN KEY ("PlaceId")
                        REFERENCES "Places" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_Questions_Scenarios_ScenarioId" FOREIGN KEY ("ScenarioId")
                        REFERENCES "Scenarios" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Questions_AccountId_ExpiresAt",
                table: "Questions",
                columns: new[] { "AccountId", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Questions_PlaceId",
                table: "Questions",
                column: "PlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_Questions_RunId",
                table: "Questions",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_Questions_ScenarioId",
                table: "Questions",
                column: "ScenarioId");

            // En dernier, pour que chaque mois reçoive les index.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(p_parent_table := 'public.Questions', p_control := 'At', p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table = 'public.Questions';""");
            migrationBuilder.DropTable(
                name: "Questions");
        }
    }
}
