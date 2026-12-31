using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SettingChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité SettingChange.
            migrationBuilder.Sql("""
                CREATE TABLE "SettingChanges" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "Subject" character varying(20) NOT NULL,
                    "Action" character varying(20) NOT NULL,
                    "TargetId" character varying(100) NOT NULL,
                    "TargetName" character varying(200) NOT NULL,
                    "PlaceIds" uuid[] NOT NULL,
                    "Origin" character varying(20) NOT NULL,
                    "AuthorId" uuid,
                    "AuthorName" character varying(200),
                    "Fields" jsonb NOT NULL,
                    CONSTRAINT "PK_SettingChanges" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_SettingChanges_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_SettingChanges_AccountId_At",
                table: "SettingChanges",
                columns: new[] { "AccountId", "At" });

            // En dernier, pour que chaque mois reçoive l'index. pg_partman crée les mois à l'avance et efface
            // les mois plus anciens que la durée de conservation, réglée au démarrage.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(p_parent_table := 'public.SettingChanges', p_control := 'At', p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table = 'public.SettingChanges';""");
            migrationBuilder.DropTable(
                name: "SettingChanges");
        }
    }
}
