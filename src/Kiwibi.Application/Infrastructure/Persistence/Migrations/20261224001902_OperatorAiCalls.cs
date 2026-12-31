using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Le journal des appels de l'assistant de l'administration. Écrit à la main, découpé par mois comme le journal des
    /// exploitants ; l'administration ajoute ses appels et les ferme, sans pouvoir en effacer.
    /// </summary>
    public partial class OperatorAiCalls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Pas de clé étrangère vers les exploitants : leur table, dans le schéma « admin », est créée plus tard
            // par l'administration elle-même.
            migrationBuilder.Sql("""
                CREATE TABLE "OperatorAiCalls" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "OperatorId" uuid,
                    "Provider" character varying(20) NOT NULL,
                    "Model" character varying(100) NOT NULL,
                    "InputTokens" bigint NOT NULL,
                    "OutputTokens" bigint NOT NULL,
                    "DurationMs" integer NOT NULL,
                    "Outcome" character varying(20) NOT NULL,
                    CONSTRAINT "PK_OperatorAiCalls" PRIMARY KEY ("Id", "At")
                ) PARTITION BY RANGE ("At");
                CREATE INDEX "IX_OperatorAiCalls_At" ON "OperatorAiCalls" ("At");
                GRANT SELECT, INSERT, UPDATE ON "OperatorAiCalls" TO kiwibi_admin;
                SELECT partman.create_parent(
                    p_parent_table := 'public.OperatorAiCalls', p_control := 'At',
                    p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM partman.part_config WHERE parent_table = 'public.OperatorAiCalls';
                DROP TABLE "OperatorAiCalls";
                """);
        }
    }
}
