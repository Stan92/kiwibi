using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SignIns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité SignIn.
            migrationBuilder.Sql("""
                CREATE TABLE "SignIns" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "UserId" uuid NOT NULL,
                    "Kind" character varying(20) NOT NULL,
                    "Address" character varying(45),
                    "Browser" character varying(300),
                    CONSTRAINT "PK_SignIns" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_SignIns_AspNetUsers_UserId" FOREIGN KEY ("UserId")
                        REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_SignIns_UserId_At",
                table: "SignIns",
                columns: new[] { "UserId", "At" });

            // En dernier, pour que chaque mois reçoive l'index. pg_partman crée les mois à l'avance et efface
            // les mois plus anciens que la durée de conservation, réglée au démarrage.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(
                    p_parent_table := 'public.SignIns', p_control := 'At',
                    p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table = 'public.SignIns';""");
            migrationBuilder.DropTable(
                name: "SignIns");
        }
    }
}
