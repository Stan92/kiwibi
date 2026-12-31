using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UnansweredQuestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité UnansweredQuestion.
            migrationBuilder.Sql("""
                CREATE TABLE "UnansweredQuestions" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "Topic" character varying(20) NOT NULL,
                    "Need" character varying(200) NOT NULL,
                    "Language" character varying(2) NOT NULL,
                    "HandledAt" timestamp with time zone,
                    CONSTRAINT "PK_UnansweredQuestions" PRIMARY KEY ("Id", "At")
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_UnansweredQuestions_Topic_Need",
                table: "UnansweredQuestions",
                columns: new[] { "Topic", "Need" });

            // En dernier, pour que chaque mois reçoive l'index. Conservation réglée au démarrage (12 mois d'office).
            migrationBuilder.Sql("""
                SELECT partman.create_parent(
                    p_parent_table := 'public.UnansweredQuestions', p_control := 'At',
                    p_interval := '1 month', p_premake := 4);
                """);

            // L'administration les lit et marque un besoin comme traité ; elle n'en écrit ni n'en efface aucune.
            migrationBuilder.Sql("""
                GRANT SELECT ON "UnansweredQuestions" TO kiwibi_admin;
                GRANT UPDATE ("HandledAt") ON "UnansweredQuestions" TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""REVOKE ALL ON "UnansweredQuestions" FROM kiwibi_admin;""");
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table = 'public.UnansweredQuestions';""");
            migrationBuilder.DropTable(
                name: "UnansweredQuestions");
        }
    }
}
