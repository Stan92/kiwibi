using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NothingLost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Lost",
                table: "ReadingHours",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TakenAt",
                table: "HomeOrders",
                type: "timestamp with time zone",
                nullable: true);

            // La porte réserve une commande, l'envoie, puis l'efface ; ou la remet en attente si rien n'est parti. La fonction
            // d'avant reste, pour une porte pas encore mise à jour : elle ne prend jamais une commande réservée.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION intake.take_orders(home text)
                RETURNS TABLE (topic text, payload text) LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM intake."SensorAccess" a WHERE a."Id" = home AND a."Commanded") THEN
                        RETURN;
                    END IF;
                    RETURN QUERY WITH taken AS (
                        DELETE FROM public."HomeOrders" o WHERE o."HomeId" = home AND o."TakenAt" IS NULL RETURNING o."Id", o."Topic", o."Payload", o."ExpiresAt")
                    SELECT t."Topic", t."Payload" FROM taken t WHERE t."ExpiresAt" > now() ORDER BY t."Id";
                END
                $$;

                CREATE FUNCTION intake.claim_orders(home text)
                RETURNS TABLE (id uuid, topic text, payload text, expires timestamptz) LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM intake."SensorAccess" a WHERE a."Id" = home AND a."Commanded") THEN
                        RETURN;
                    END IF;
                    DELETE FROM public."HomeOrders" o WHERE o."HomeId" = home AND o."ExpiresAt" <= now();
                    RETURN QUERY WITH taken AS (
                        UPDATE public."HomeOrders" o SET "TakenAt" = now() WHERE o."HomeId" = home AND o."TakenAt" IS NULL
                        RETURNING o."Id", o."Topic", o."Payload", o."ExpiresAt")
                    SELECT t."Id", t."Topic"::text, t."Payload"::text, t."ExpiresAt" FROM taken t ORDER BY t."Id";
                END
                $$;

                CREATE FUNCTION intake.settle_order(home text, command uuid, is_over boolean)
                RETURNS void LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                    DELETE FROM public."HomeOrders" o WHERE is_over AND o."Id" = command AND o."HomeId" = home AND o."TakenAt" IS NOT NULL;
                    UPDATE public."HomeOrders" o SET "TakenAt" = NULL WHERE NOT is_over AND o."Id" = command AND o."HomeId" = home;
                $$;

                REVOKE ALL ON FUNCTION intake.claim_orders(text), intake.settle_order(text, uuid, boolean) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION intake.claim_orders(text), intake.settle_order(text, uuid, boolean) TO kiwibi_intake;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP FUNCTION intake.claim_orders(text);
                DROP FUNCTION intake.settle_order(text, uuid, boolean);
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

            migrationBuilder.DropColumn(
                name: "Lost",
                table: "ReadingHours");

            migrationBuilder.DropColumn(
                name: "TakenAt",
                table: "HomeOrders");
        }
    }
}
