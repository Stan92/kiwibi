using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlugCommands : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Commanded",
                table: "Sensors",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Peut recevoir ses commandes : une maison, et une prise que l'on a permis de commander.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash", s."Home", s."Home" OR s."Commanded" AS "Commanded"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL
                        AND NOT EXISTS (SELECT 1 FROM public."Devices" d WHERE d."Id" = s."Id" AND d."DeletedAt" IS NOT NULL);

                CREATE OR REPLACE FUNCTION intake.take_orders(home text)
                RETURNS TABLE (topic text, payload text) LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM intake."SensorAccess" a WHERE a."Id" = home AND a."Commanded") THEN
                        RETURN;
                    END IF;
                    RETURN QUERY WITH taken AS (
                        DELETE FROM public."HomeOrders" o WHERE o."HomeId" = home RETURNING o."Id", o."Topic", o."Payload", o."ExpiresAt")
                    SELECT t."Topic", t."Payload" FROM taken t WHERE t."ExpiresAt" > now() ORDER BY t."Id";
                END
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Une colonne ne se retire pas d'une vue : elle est refaite.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION intake.take_orders(home text)
                RETURNS TABLE (topic text, payload text) LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM intake."SensorAccess" a WHERE a."Id" = home AND a."Home") THEN
                        RETURN;
                    END IF;
                    RETURN QUERY WITH taken AS (
                        DELETE FROM public."HomeOrders" o WHERE o."HomeId" = home RETURNING o."Id", o."Topic", o."Payload", o."ExpiresAt")
                    SELECT t."Topic", t."Payload" FROM taken t WHERE t."ExpiresAt" > now() ORDER BY t."Id";
                END
                $$;
                DROP VIEW intake."SensorAccess";
                CREATE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash", s."Home"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL
                        AND NOT EXISTS (SELECT 1 FROM public."Devices" d WHERE d."Id" = s."Id" AND d."DeletedAt" IS NOT NULL);
                GRANT SELECT ON intake."SensorAccess" TO kiwibi_intake;
                """);

            migrationBuilder.DropColumn(
                name: "Commanded",
                table: "Sensors");
        }
    }
}
