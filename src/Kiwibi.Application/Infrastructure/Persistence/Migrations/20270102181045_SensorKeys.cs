using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SensorKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "KeyHash",
                table: "Sensors",
                type: "bytea",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Sensors_KeyHash",
                table: "Sensors",
                column: "KeyHash",
                unique: true);

            // La porte cherche aussi par cette empreinte.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash", s."Home", s."Home" OR s."Commanded" AS "Commanded", s."Relay", s."KeyHash"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL AND s."Serial" IS NULL
                        AND NOT EXISTS (SELECT 1 FROM public."Devices" d WHERE d."Id" = s."Id" AND d."DeletedAt" IS NOT NULL);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Une colonne ne se retire pas d'une vue : elle est refaite.
            migrationBuilder.Sql("""
                DROP VIEW intake."SensorAccess";
                CREATE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash", s."Home", s."Home" OR s."Commanded" AS "Commanded", s."Relay"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL AND s."Serial" IS NULL
                        AND NOT EXISTS (SELECT 1 FROM public."Devices" d WHERE d."Id" = s."Id" AND d."DeletedAt" IS NOT NULL);
                GRANT SELECT ON intake."SensorAccess" TO kiwibi_intake;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Sensors_KeyHash",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "KeyHash",
                table: "Sensors");
        }
    }
}
