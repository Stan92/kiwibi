using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ConnectionRefusals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Pas de clé vers
            // Devices : les lignes d'un appareil effacé partent avec leur mois.
            migrationBuilder.Sql("""
                CREATE TABLE "ConnectionRefusals" (
                    "DeviceId" character varying(20) NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "Count" integer NOT NULL,
                    "FirstAt" timestamp with time zone NOT NULL,
                    "LastAt" timestamp with time zone NOT NULL,
                    CONSTRAINT "PK_ConnectionRefusals" PRIMARY KEY ("DeviceId", "At")
                ) PARTITION BY RANGE ("At");
                """);
            migrationBuilder.Sql("""
                SELECT partman.create_parent(p_parent_table := 'public.ConnectionRefusals', p_control := 'At', p_interval := '1 month', p_premake := 4);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM partman.part_config WHERE parent_table = 'public.ConnectionRefusals';""");
            migrationBuilder.DropTable(
                name: "ConnectionRefusals");
        }
    }
}
